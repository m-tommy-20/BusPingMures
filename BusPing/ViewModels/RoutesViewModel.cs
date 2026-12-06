using System.Collections.ObjectModel;
using System.Text.Json;
using BusPing.Localization;
using BusPing.Models;
using BusPing.Services;
using BusPing.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusPing.ViewModels;

public sealed partial class RoutesViewModel : BaseViewModel
{
    private readonly IGtfsService _gtfs;
    private readonly ILiveVehicleService _live;
    private readonly SemaphoreSlim _locationsGate = new(1, 1);
    private readonly Dictionary<string, TrackState> _tracks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _directionHints = new(StringComparer.Ordinal);

    private const string DirectionHintsKey = "routes.directionHints";

    private GtfsData? _data;
    private List<RouteItemViewModel> _allRoutes = [];
    private string _originName = string.Empty;

    public RoutesViewModel(IGtfsService gtfs, ILiveVehicleService live)
    {
        _gtfs = gtfs;
        _live = live;
        Title = Loc.T("Tab_Routes");
        LoadDirectionHints();
    }

    private void LoadDirectionHints()
    {
        var json = Preferences.Get(DirectionHintsKey, string.Empty);
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (loaded is not null)
            {
                foreach (var hint in loaded)
                {
                    _directionHints[hint.Key] = hint.Value;
                }
            }
        }
        catch (JsonException)
        {
            // Ignore a corrupt hint cache.
        }
    }

    public string Title { get; }

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private RouteItemViewModel? _selectedRoute;

    [ObservableProperty]
    private DirectionOption? _selectedDirection;

    [ObservableProperty]
    private RouteDepartureItem? _selectedDeparture;

    [ObservableProperty]
    private string _timelineSummary = Loc.T("Routes_ChooseLine");

    [ObservableProperty]
    private string _departuresDayText = string.Empty;

    [ObservableProperty]
    private double _routesListHeight = 64;

    [ObservableProperty]
    private IReadOnlyList<CurrentLocationItem> _currentLocations = [];

    public ObservableCollection<RouteItemViewModel> Routes { get; } = [];
    public ObservableCollection<DirectionOption> Directions { get; } = [];
    public ObservableCollection<RouteDepartureItem> Departures { get; } = [];
    public ObservableCollection<TimelineStopViewModel> Timeline { get; } = [];

    public bool HasLocations => CurrentLocations.Count > 0;
    public bool HasNoLocations => !HasLocations;

    protected override void RefreshLocalizedText()
    {
        base.RefreshLocalizedText();

        if (SelectedDirection is { } direction)
        {
            BuildDepartures(direction);
        }
        else
        {
            TimelineSummary = Loc.T("Routes_ChooseLine");
            DeparturesDayText = string.Empty;
        }
    }

    partial void OnCurrentLocationsChanged(IReadOnlyList<CurrentLocationItem> value)
    {
        OnPropertyChanged(nameof(HasLocations));
        OnPropertyChanged(nameof(HasNoLocations));
    }

    public async Task InitializeAsync()
    {
        if (_data is not null)
        {
            await RefreshLocationsAsync();
            return;
        }

        IsBusy = true;
        try
        {
            _data = await _gtfs.LoadAsync();

            var stopNamesByRoute = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var trip in _data.Trips.Values)
            {
                if (!stopNamesByRoute.TryGetValue(trip.RouteId, out var names))
                {
                    names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    stopNamesByRoute[trip.RouteId] = names;
                }

                foreach (var stopTime in _data.StopTimes(trip.Id))
                {
                    if (_data.FindStop(stopTime.StopId) is { } stop)
                    {
                        names.Add(stop.Name);
                    }
                }
            }

            _allRoutes = _data.Routes.Values
                .Select(route => new RouteItemViewModel(
                    route,
                    _data.Trips.Values.Count(t => t.RouteId == route.Id),
                    _data.Trips.Values
                        .Where(t => t.RouteId == route.Id)
                        .SelectMany(t => _data.StopTimes(t.Id))
                        .Select(st => st.StopId)
                        .Distinct()
                        .Count(),
                    stopNamesByRoute.GetValueOrDefault(route.Id)?.ToList() ?? []))
                .OrderBy(r => r.Route.ShortName, RouteNumberComparer.Instance)
                .ToList();

            ApplyFilter();
            await RefreshLocationsAsync();
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        _data = null;
        _allRoutes = [];
        _tracks.Clear();
        Routes.Clear();
        Directions.Clear();
        Departures.Clear();
        Timeline.Clear();
        CurrentLocations = [];
        TimelineSummary = Loc.T("Routes_ChooseLine");
        DeparturesDayText = string.Empty;
        await InitializeAsync();
    }

    [RelayCommand]
    private async Task RefreshLocationsAsync()
    {
        await _locationsGate.WaitAsync();
        try
        {
            if (_data is null || SelectedRoute is null)
            {
                await MainThread.InvokeOnMainThreadAsync(() => CurrentLocations = []);
                return;
            }

            var vehicles = await _live.GetVehiclesAsync();
            var today = DateOnly.FromDateTime(DateTime.Now);
            var now = DateTimeOffset.Now;
            var hintsChanged = false;

            // Build the new list first; the visible list is only replaced once
            // it is complete, so it never blanks out during a refresh.
            var items = new List<CurrentLocationItem>();

            foreach (var vehicle in vehicles.Where(v =>
                         RouteMatcher.Matches(
                             SelectedRoute.Route.ShortName,
                             SelectedRoute.Route.Id,
                             v.Route,
                             v.RouteId)))
            {
                var track = _tracks.GetValueOrDefault(vehicle.VehicleId);
                var moved = track is null
                    ? 0
                    : Geo.DistanceMeters(track.Lat, track.Lon, vehicle.Latitude, vehicle.Longitude);

                // A derived bearing is more reliable than the GPS bearing when
                // the bus is stopped or crawling in traffic.
                double? movementBearing = null;
                if (moved > 10)
                {
                    movementBearing = Geo.Bearing(
                        track!.Lat, track.Lon, vehicle.Latitude, vehicle.Longitude);
                }

                var effectiveBearing = movementBearing ?? track?.Bearing ?? vehicle.Bearing;
                var speed = vehicle.SpeedMetersPerSecond ?? (vehicle.Speed ?? 0) / 3.6;

                var geometry = TripMatcher.Match(
                    _data, vehicle, SelectedRoute.Route.Id, today, effectiveBearing);

                var exactTrip = vehicle.TripId is { } tripId ? _data.FindTrip(tripId) : null;
                var candidateTrip = exactTrip ?? geometry?.Trip;

                // A confirmed trip can be stale; a moving bus whose geometry
                // clearly belongs to the other direction wins.
                if (exactTrip is not null &&
                    geometry is not null &&
                    movementBearing is not null &&
                    moved >= 25 &&
                    geometry.Trip.DirectionId != exactTrip.DirectionId &&
                    geometry.BearingDelta < 35 &&
                    geometry.DistanceMeters < 80)
                {
                    candidateTrip = geometry.Trip;
                }

                var candidateDirection = candidateTrip?.DirectionId;
                var terminusDirection = DirectionAtTerminus(
                    _data, SelectedRoute.Route.Id, vehicle);

                var currentDirection = track?.DirectionId;
                var pendingDirection = track?.PendingDirectionId;
                var pendingCount = track?.PendingCount ?? 0;
                string? chosenDirection;

                if (currentDirection is null)
                {
                    chosenDirection = terminusDirection ?? candidateDirection ?? vehicle.DirectionId
                        ?? _directionHints.GetValueOrDefault(vehicle.VehicleId);
                }
                else if (terminusDirection is not null && terminusDirection != currentDirection)
                {
                    // The bus is at the first stop of another direction: that is
                    // the turnaround, so the direction changes immediately.
                    chosenDirection = terminusDirection;
                    pendingDirection = null;
                    pendingCount = 0;
                }
                else if (candidateDirection is null || candidateDirection == currentDirection)
                {
                    chosenDirection = candidateDirection ?? currentDirection;
                    pendingDirection = null;
                    pendingCount = 0;
                }
                else if (movementBearing is not null &&
                         moved >= 25 &&
                         geometry is not null &&
                         geometry.BearingDelta < 35)
                {
                    // A direction change mid-route must be confirmed twice in a
                    // row; single noisy samples are ignored.
                    pendingCount = pendingDirection == candidateDirection ? pendingCount + 1 : 1;
                    pendingDirection = candidateDirection;

                    if (pendingCount >= 2)
                    {
                        chosenDirection = candidateDirection;
                        pendingDirection = null;
                        pendingCount = 0;
                    }
                    else
                    {
                        chosenDirection = currentDirection;
                    }
                }
                else
                {
                    chosenDirection = currentDirection;
                }

                if (chosenDirection is not null &&
                    _directionHints.GetValueOrDefault(vehicle.VehicleId) != chosenDirection)
                {
                    _directionHints[vehicle.VehicleId] = chosenDirection;
                    hintsChanged = true;
                }

                if (SelectedDirection is { } selected &&
                    chosenDirection is not null &&
                    chosenDirection != selected.DirectionId)
                {
                    continue;
                }

                _tracks[vehicle.VehicleId] = new TrackState
                {
                    Lat = vehicle.Latitude,
                    Lon = vehicle.Longitude,
                    Bearing = effectiveBearing,
                    DirectionId = chosenDirection,
                    PendingDirectionId = pendingDirection,
                    PendingCount = pendingCount,
                    SeenAt = now,
                };

                var trip = chosenDirection is null
                    ? candidateTrip
                    : exactTrip?.DirectionId == chosenDirection
                        ? exactTrip
                        : TripForDirection(chosenDirection) ?? candidateTrip;

                var (stopName, atStop) = trip is null
                    ? LocateWithoutTrip(_data, vehicle)
                    : LocateOnTrip(_data, trip, vehicle);

                if (!string.IsNullOrEmpty(stopName))
                {
                    items.Add(new CurrentLocationItem(
                        vehicle.VehicleId,
                        atStop,
                        stopName));
                }
            }

            foreach (var stale in _tracks.Where(t => now - t.Value.SeenAt > TimeSpan.FromMinutes(30))
                         .Select(t => t.Key).ToList())
            {
                _tracks.Remove(stale);
            }

            await MainThread.InvokeOnMainThreadAsync(() => CurrentLocations = items);

            if (hintsChanged)
            {
                Preferences.Set(DirectionHintsKey, JsonSerializer.Serialize(_directionHints));
            }
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
            HasError = true;
        }
        finally
        {
            _locationsGate.Release();
        }
    }

    /// <summary>First trip of a direction, used for stop progression display.</summary>
    private Trip? TripForDirection(string directionId) =>
        _data?.Trips.Values.FirstOrDefault(t =>
            t.RouteId == SelectedRoute?.Route.Id && t.DirectionId == directionId);

    /// <summary>
    /// Uses the operator's next stop when available, otherwise finds the first
    /// stop ahead along the shape. Never picks a stop just behind the bus.
    /// </summary>
    private static (string? Name, bool AtStop) LocateOnTrip(
        GtfsData data, Trip trip, VehiclePosition vehicle)
    {
        var calls = data.StopTimes(trip.Id);
        if (calls.Count == 0)
        {
            return (null, false);
        }

        StopTime? next = null;
        StopTime? current = null;

        var scheduledId = vehicle.Schedule?.StopId;
        if (!string.IsNullOrEmpty(scheduledId))
        {
            var index = calls.ToList().FindIndex(c => c.StopId == scheduledId);
            if (index >= 0)
            {
                next = calls[index];
                current = index > 0 ? calls[index - 1] : null;
            }
        }

        if (next is null &&
            !string.IsNullOrEmpty(vehicle.Schedule?.StopName))
        {
            var name = vehicle.Schedule.StopName;
            var index = calls.ToList().FindIndex(c =>
                string.Equals(data.FindStop(c.StopId)?.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                next = calls[index];
                current = index > 0 ? calls[index - 1] : null;
            }
        }

        if (next is null &&
            trip.ShapeId is { } shapeId &&
            data.Shapes.TryGetValue(shapeId, out var shape) &&
            ShapeMatching.Project(shape, vehicle.Latitude, vehicle.Longitude) is { } vehicleProjection)
        {
            for (var i = 0; i < calls.Count; i++)
            {
                var stop = data.FindStop(calls[i].StopId);
                if (stop is null ||
                    ShapeMatching.Project(shape, stop.Latitude, stop.Longitude) is not { } projection)
                {
                    continue;
                }

                if (projection.AlongMeters >= vehicleProjection.AlongMeters - 30)
                {
                    next = calls[i];
                    current = i > 0 ? calls[i - 1] : null;
                    break;
                }
            }

            if (next is null)
            {
                next = calls[^1];
                current = calls.Count > 1 ? calls[^2] : null;
            }
        }

        if (next is null)
        {
            return (null, false);
        }

        var nextStop = data.FindStop(next.StopId);
        var currentStop = current is null ? null : data.FindStop(current.StopId);

        var atNext = nextStop is not null && Geo.DistanceMeters(nextStop, vehicle) <= 120;
        var atCurrent = currentStop is not null && Geo.DistanceMeters(currentStop, vehicle) <= 120;

        if (atNext)
        {
            return (nextStop!.Name, true);
        }

        if (atCurrent)
        {
            return (currentStop!.Name, true);
        }

        return (nextStop?.Name, false);
    }

    private static (string? Name, bool AtStop) LocateWithoutTrip(
        GtfsData data, VehiclePosition vehicle)
    {
        var nearest = data.Stops.Values
            .OrderBy(s => Geo.DistanceMeters(s, vehicle))
            .FirstOrDefault();

        if (nearest is null)
        {
            return (null, false);
        }

        return (nearest.Name, Geo.DistanceMeters(nearest, vehicle) <= 120);
    }

    /// <summary>Direction whose first stop the vehicle is sitting at.</summary>
    private static string? DirectionAtTerminus(
        GtfsData data, string routeId, VehiclePosition vehicle)
    {
        foreach (var trip in data.Trips.Values.Where(t => t.RouteId == routeId))
        {
            var first = data.StopTimes(trip.Id).FirstOrDefault();
            if (first is null || data.FindStop(first.StopId) is not { } stop)
            {
                continue;
            }

            if (Geo.DistanceMeters(stop, vehicle) <= 120)
            {
                return trip.DirectionId;
            }
        }

        return null;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedRouteChanged(RouteItemViewModel? value)
    {
        Directions.Clear();
        Departures.Clear();
        Timeline.Clear();

        if (value is null || _data is null)
        {
            return;
        }

        foreach (var group in _data.Trips.Values
                     .Where(t => t.RouteId == value.Route.Id)
                     .GroupBy(t => t.DirectionId)
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var firstTrip = group.OrderBy(t => t.Id, StringComparer.Ordinal).First();
            var firstCall = _data.StopTimes(firstTrip.Id).FirstOrDefault();
            var origin = firstCall is null ? string.Empty : _data.FindStop(firstCall.StopId)?.Name ?? string.Empty;
            var headsign = firstTrip.Headsign?.Trim() ?? string.Empty;

            var label = !string.IsNullOrEmpty(origin) && !string.IsNullOrEmpty(headsign)
                ? string.Equals(origin, headsign, StringComparison.OrdinalIgnoreCase)
                    ? headsign
                    : $"{origin} → {headsign}"
                : !string.IsNullOrEmpty(headsign)
                    ? headsign
                    : Loc.F("Common_DirectionNumber", group.Key);

            Directions.Add(new DirectionOption(group.Key, label, firstTrip));
        }

        SelectedDirection = Directions.FirstOrDefault();
    }

    [RelayCommand]
    private void SelectDeparture(RouteDepartureItem? departure)
    {
        if (departure is not null)
        {
            SelectedDeparture = departure;
        }
    }

    partial void OnSelectedDirectionChanged(DirectionOption? value)
    {
        BuildDepartures(value);
        _ = RefreshLocationsAsync();
    }

    partial void OnSelectedDepartureChanged(RouteDepartureItem? value)
    {
        foreach (var departure in Departures)
        {
            departure.IsSelected = departure == value;
        }

        BuildTimeline(value);
    }

    private void BuildDepartures(DirectionOption? direction)
    {
        Departures.Clear();
        SelectedDeparture = null;
        DeparturesDayText = string.Empty;

        if (direction is null || _data is null || SelectedRoute is null)
        {
            TimelineSummary = Loc.T("Routes_ChooseLineDirection");
            return;
        }

        var now = DateTimeOffset.Now;
        var nowMinutes = now.Hour * 60 + now.Minute;

        for (var offset = 0; offset <= 7; offset++)
        {
            var date = now.LocalDateTime.Date.AddDays(offset);
            var serviceDate = DateOnly.FromDateTime(date);

            var trips = _data.Trips.Values.Where(t =>
                t.RouteId == SelectedRoute.Route.Id &&
                t.DirectionId == direction.DirectionId &&
                _data.IsServiceRunning(t.ServiceId, serviceDate)).ToList();

            if (trips.Count == 0)
            {
                continue;
            }

            var byTime = new SortedDictionary<int, RouteDepartureItem>();

            foreach (var trip in trips)
            {
                var first = _data.StopTimes(trip.Id).FirstOrDefault();
                if (first is null)
                {
                    continue;
                }

                var minutes = first.DepartureSeconds / 60 % (24 * 60);
                byTime.TryAdd(minutes, new RouteDepartureItem(
                    minutes, $"{minutes / 60:00}:{minutes % 60:00}", trip.Id));
            }

            if (byTime.Count == 0)
            {
                continue;
            }

            // On the current day, skip if every departure has already left.
            var upcoming = offset == 0
                ? byTime.Keys.Where(m => m >= nowMinutes).ToList()
                : byTime.Keys.ToList();

            if (upcoming.Count == 0)
            {
                continue;
            }

            foreach (var option in byTime.Values)
            {
                Departures.Add(option);
            }

            _originName = _data.FindStop(
                _data.StopTimes(byTime.Values.First().TripId).First().StopId)?.Name ?? string.Empty;

            DeparturesDayText = offset switch
            {
                0 => Loc.T("Common_Today"),
                1 => Loc.T("Common_Tomorrow"),
                _ => date.ToString("dddd", Loc.Culture),
            };

            SelectedDeparture = Departures.FirstOrDefault(d => d.Minutes >= nowMinutes)
                                ?? Departures.First();
            return;
        }

        DeparturesDayText = Loc.T("Routes_NoService7");
        TimelineSummary = Loc.T("Routes_NoScheduledDepartures");
    }

    private void BuildTimeline(RouteDepartureItem? departure)
    {
        Timeline.Clear();

        if (departure is null || _data is null)
        {
            TimelineSummary = Loc.T("Routes_ChooseDeparture");
            return;
        }

        var calls = _data.StopTimes(departure.TripId);
        foreach (var call in calls)
        {
            if (_data.FindStop(call.StopId) is { } stop)
            {
                Timeline.Add(new TimelineStopViewModel(call, stop));
            }
        }

        var first = calls.FirstOrDefault();
        var last = calls.LastOrDefault();
        TimelineSummary = first is null || last is null
            ? Loc.T("Routes_NoStops")
            : Loc.F(
                "Routes_TimelineSummary",
                $"{first.Departure.Hours:00}:{first.Departure.Minutes:00}",
                _originName,
                Loc.Count(calls.Count, "Noun_Stop_One", "Noun_Stop_Many"),
                $"{last.Arrival.Hours:00}:{last.Arrival.Minutes:00}");
    }

    private void ApplyFilter()
    {
        var query = BusPing.Services.SearchText.Fold(SearchText.Trim());
        var filtered = string.IsNullOrEmpty(query)
            ? _allRoutes
            : _allRoutes
                .Where(r => r.Matches(query))
                .ToList();

        Routes.Clear();
        foreach (var route in filtered)
        {
            Routes.Add(route);
        }

        RoutesListHeight = Math.Clamp(filtered.Count * 62, 62, 200);
    }

    private sealed class TrackState
    {
        public double Lat { get; init; }
        public double Lon { get; init; }
        public double? Bearing { get; init; }
        public string? DirectionId { get; init; }
        public string? PendingDirectionId { get; init; }
        public int PendingCount { get; init; }
        public DateTimeOffset SeenAt { get; init; }
    }
}
