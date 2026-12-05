using BusPing.Models;
using BusPing.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace BusPing.Services;

/// <summary>
/// Plans direct A→B trips from live buses and tracks an active commute until
/// the destination.
/// </summary>
public sealed class CommuteService : ICommuteService
{
    private static readonly string StorePath = JsonStore.AppDataPath("active-commute.json");
    private static readonly TimeSpan MaxLiveLookahead = TimeSpan.FromMinutes(45);

    private readonly IGtfsService _gtfs;
    private readonly ILiveVehicleService _live;
    private readonly IEtaService _eta;
    private readonly ICommuteNotifier _notifier;
    private readonly ILogger<CommuteService> _logger;

    public CommuteService(
        IGtfsService gtfs,
        ILiveVehicleService live,
        IEtaService eta,
        ICommuteNotifier notifier,
        ILogger<CommuteService> logger)
    {
        _gtfs = gtfs;
        _live = live;
        _eta = eta;
        _notifier = notifier;
        _logger = logger;
    }

    public ActiveCommute? Active { get; private set; }

    public CommuteStatus? Status { get; private set; }

    public event EventHandler? Changed;

    public async Task RestoreAsync(CancellationToken cancellationToken = default)
    {
        Active ??= await JsonStore.ReadAsync<ActiveCommute>(StorePath, cancellationToken);
        if (Active is not null)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task<IReadOnlyList<CommuteOption>> FindOptionsAsync(
        IReadOnlyList<StopDistance> boardingStops,
        Stop destination,
        CancellationToken cancellationToken = default)
    {
        if (boardingStops.Count == 0)
        {
            return [];
        }

        var data = await _gtfs.LoadAsync(cancellationToken: cancellationToken);
        var vehicles = await _live.GetVehiclesAsync(cancellationToken);
        var today = DateOnly.FromDateTime(DateTime.Now);
        var now = DateTimeOffset.Now;
        var options = new List<CommuteOption>();
        var liveKeys = new HashSet<string>(StringComparer.Ordinal);
        var scheduled = new Dictionary<string, CommuteOption>(StringComparer.Ordinal);

        foreach (var vehicle in vehicles)
        {
            var route = data.Routes.Values.FirstOrDefault(r =>
                RouteMatcher.Matches(r.ShortName, r.Id, vehicle.Route, vehicle.RouteId));
            if (route is null)
            {
                continue;
            }

            var trip = vehicle.TripId is { } tripId ? data.FindTrip(tripId) : null;
            var isExact = trip is not null;
            trip ??= TripMatcher.Match(data, vehicle, route.Id, today)?.Trip;
            if (trip is null)
            {
                continue;
            }

            var calls = data.StopTimes(trip.Id);

            foreach (var candidate in boardingStops)
            {
                var boardingIndex = FindIndex(calls, candidate.Stop.Id);
                if (boardingIndex < 0)
                {
                    continue;
                }

                var destinationIndex = FindIndexAfter(calls, destination.Id, boardingIndex);
                if (destinationIndex < 0)
                {
                    continue;
                }

                var boarding = calls[boardingIndex];
                var destinationCall = calls[destinationIndex];
                var rideSeconds = destinationCall.ArrivalSeconds - boarding.DepartureSeconds;
                if (rideSeconds <= 0)
                {
                    continue;
                }

                var eta = _eta.Compute(data, vehicle, trip, boarding, now, isExact);
                if (eta is null || eta.HasPassed || eta.Minutes > MaxLiveLookahead.TotalMinutes)
                {
                    continue;
                }

                var walkMinutes = WalkMinutes(candidate.Meters);
                var waitMinutes = Math.Max(eta.Minutes, walkMinutes);

                options.Add(new CommuteOption(
                    trip.RouteId,
                    route.ShortName,
                    trip.DirectionId,
                    trip.Headsign,
                    trip.Id,
                    today,
                    candidate.Stop,
                    boarding.Sequence,
                    destination,
                    destinationCall.Sequence,
                    boarding.DepartureSeconds,
                    destinationCall.ArrivalSeconds,
                    candidate.Meters,
                    eta.Minutes,
                    vehicle.VehicleId,
                    true,
                    now.AddMinutes(waitMinutes + rideSeconds / 60.0)));

                liveKeys.Add($"{trip.Id}|{candidate.Stop.Id}");
                break; // nearest candidate first
            }
        }

        // Scheduled fallback for trips that are not currently visible live.
        var nowSeconds = now.Hour * 3600 + now.Minute * 60 + now.Second;

        foreach (var trip in data.Trips.Values)
        {
            if (!data.IsServiceRunning(trip.ServiceId, today))
            {
                continue;
            }

            var calls = data.StopTimes(trip.Id);
            foreach (var candidate in boardingStops)
            {
                if (liveKeys.Contains($"{trip.Id}|{candidate.Stop.Id}"))
                {
                    continue;
                }

                var boardingIndex = FindIndex(calls, candidate.Stop.Id);
                if (boardingIndex < 0)
                {
                    continue;
                }

                var destinationIndex = FindIndexAfter(calls, destination.Id, boardingIndex);
                if (destinationIndex < 0)
                {
                    continue;
                }

                var boarding = calls[boardingIndex];
                var destinationCall = calls[destinationIndex];
                var rideSeconds = destinationCall.ArrivalSeconds - boarding.DepartureSeconds;
                if (rideSeconds <= 0 || boarding.DepartureSeconds < nowSeconds)
                {
                    continue;
                }

                var route = data.FindRoute(trip.RouteId);
                if (route is null)
                {
                    continue;
                }

                var wait = (boarding.DepartureSeconds - nowSeconds) / 60.0 + WalkMinutes(candidate.Meters);
                var key = $"{trip.RouteId}|{trip.DirectionId}|{candidate.Stop.Id}|{boarding.DepartureSeconds}";

                scheduled[key] = new CommuteOption(
                    trip.RouteId,
                    route.ShortName,
                    trip.DirectionId,
                    trip.Headsign,
                    trip.Id,
                    today,
                    candidate.Stop,
                    boarding.Sequence,
                    destination,
                    destinationCall.Sequence,
                    boarding.DepartureSeconds,
                    destinationCall.ArrivalSeconds,
                    candidate.Meters,
                    null,
                    null,
                    false,
                    now.AddMinutes(wait + rideSeconds / 60.0));
            }
        }

        // Live matching is not always exact: a delayed vehicle can map to the
        // same scheduled trip that the fallback also lists. Collapse those on
        // the trip's boarding call, always keeping the live entry.
        var unique = new Dictionary<string, CommuteOption>(StringComparer.Ordinal);
        foreach (var option in options)
        {
            unique.TryAdd(OptionKey(option), option);
        }

        foreach (var option in scheduled.Values)
        {
            unique.TryAdd(OptionKey(option), option);
        }

        return unique.Values
            .OrderBy(o => o.ArrivalAt)
            .Take(20)
            .ToList();
    }

    public async Task StartAsync(CommuteOption option, CancellationToken cancellationToken = default)
    {
        Active = new ActiveCommute
        {
            State = CommuteState.Waiting,
            RouteId = option.RouteId,
            RouteShortName = option.RouteShortName,
            DirectionId = option.DirectionId,
            Headsign = option.Headsign,
            TripId = option.TripId,
            ServiceDate = option.ServiceDate,
            BoardingStopId = option.BoardingStop.Id,
            BoardingStopName = option.BoardingStop.Name,
            BoardingSequence = option.BoardingSequence,
            BoardingLatitude = option.BoardingStop.Latitude,
            BoardingLongitude = option.BoardingStop.Longitude,
            BoardingWalkMeters = option.WalkMeters,
            DestinationStopId = option.DestinationStop.Id,
            DestinationStopName = option.DestinationStop.Name,
            DestinationSequence = option.DestinationSequence,
            DestinationLatitude = option.DestinationStop.Latitude,
            DestinationLongitude = option.DestinationStop.Longitude,
            VehicleId = option.VehicleId,
            StartedAt = DateTimeOffset.Now,
        };

        Status = null;
        await _notifier.ClearAsync(cancellationToken);
        await PersistAsync(cancellationToken);
        await _notifier.UpdateWaitingAsync(Active!, null, cancellationToken);
        _logger.LogInformation(
            "Commute started: line {Line} {From} -> {To}",
            option.RouteShortName, option.BoardingStop.Name, option.DestinationStop.Name);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task ConfirmBoardingAsync(Guid commuteId, CancellationToken cancellationToken = default)
    {
        if (Active is null || Active.Id != commuteId)
        {
            return;
        }

        Active.State = CommuteState.Onboard;
        await PersistAsync(cancellationToken);
        await _notifier.ClearAsync(cancellationToken);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task CancelAsync(CancellationToken cancellationToken = default)
    {
        Active = null;
        Status = null;
        try
        {
            File.Delete(StorePath);
        }
        catch (IOException)
        {
            // Ignore; the next save overwrites anyway.
        }

        await _notifier.ClearAsync(cancellationToken);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task TickAsync(CancellationToken cancellationToken = default)
    {
        if (Active is not { } active)
        {
            return;
        }

        try
        {
            var data = await _gtfs.LoadAsync(cancellationToken: cancellationToken);
            var vehicles = await _live.GetVehiclesAsync(cancellationToken);
            var trip = data.FindTrip(active.TripId);
            var calls = trip is null ? [] : data.StopTimes(trip.Id);

            if (trip is null || calls.Count == 0)
            {
                Status = new CommuteStatus(active, null, null, true);
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }

            var vehicle = FindVehicle(data, active, vehicles);
            if (vehicle is null)
            {
                Status = new CommuteStatus(active, null, null, true);
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }

            active.VehicleId = vehicle.VehicleId;

            if (active.State == CommuteState.Waiting)
            {
                var boarding = calls.FirstOrDefault(c => c.Sequence == active.BoardingSequence)
                               ?? calls.FirstOrDefault(c => c.StopId == active.BoardingStopId);
                if (boarding is null)
                {
                    return;
                }

                var eta = _eta.Compute(data, vehicle, trip, boarding, DateTimeOffset.Now, true);
                if (eta is null)
                {
                    await _notifier.UpdateWaitingAsync(active, null, cancellationToken);
                    Status = new CommuteStatus(active, null, null, true);
                    Changed?.Invoke(this, EventArgs.Empty);
                    return;
                }

                if (eta.HasPassed)
                {
                    await _notifier.UpdateWaitingAsync(active, null, cancellationToken);
                    Status = new CommuteStatus(active, null, null, true);
                    Changed?.Invoke(this, EventArgs.Empty);
                    return;
                }

                if (!active.BusSoonNotified && eta.Minutes <= 5)
                {
                    active.BusSoonNotified = true;
                    await _notifier.ShowBusSoonAsync(active, eta.Minutes, cancellationToken);
                    await PersistAsync(cancellationToken);
                }

                if (!active.BoardingPromptNotified &&
                    (eta.IsAtStop || eta.Minutes <= 1.2))
                {
                    active.BoardingPromptNotified = true;
                    await _notifier.ShowBoardingPromptAsync(active, cancellationToken);
                    await PersistAsync(cancellationToken);
                }

                await _notifier.UpdateWaitingAsync(active, eta.Minutes, cancellationToken);
                Status = new CommuteStatus(active, null, eta.Minutes, false);
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }

            var destinationIndex = calls
                .Select((call, index) => (call, index))
                .FirstOrDefault(x => x.call.Sequence == active.DestinationSequence)
                .index;
            if (destinationIndex <= 0)
            {
                destinationIndex = calls.ToList().FindLastIndex(c => c.StopId == active.DestinationStopId);
            }

            var nextIndex = FindNextStopIndex(data, trip, vehicle, calls);
            if (destinationIndex < 0 || nextIndex < 0)
            {
                Status = new CommuteStatus(active, null, null, true);
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }

            var stopsRemaining = destinationIndex - nextIndex;
            var destination = calls[destinationIndex];
            var etaToDestination = _eta.Compute(data, vehicle, trip, destination, DateTimeOffset.Now, true);
            var minutes = etaToDestination?.Minutes;

            if (stopsRemaining < 0 || etaToDestination?.HasPassed == true)
            {
                if (!active.ArrivalNotified)
                {
                    active.ArrivalNotified = true;
                    await _notifier.ShowArrivedAsync(active, cancellationToken);
                }

                await _notifier.ClearAsync(cancellationToken);
                Active = null;
                Status = null;
                try
                {
                    File.Delete(StorePath);
                }
                catch (IOException)
                {
                }

                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (!active.DestinationSoonNotified && stopsRemaining <= 2)
            {
                active.DestinationSoonNotified = true;
                await _notifier.ShowDestinationSoonAsync(active, stopsRemaining, cancellationToken);
                await PersistAsync(cancellationToken);
            }

            await _notifier.UpdateOnboardAsync(active, stopsRemaining, minutes, cancellationToken);
            Status = new CommuteStatus(active, stopsRemaining, minutes, false);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Commute evaluation failed");
        }
    }

    private static VehiclePosition? FindVehicle(
        GtfsData data, ActiveCommute active, IReadOnlyList<VehiclePosition> vehicles)
    {
        if (active.VehicleId is { } id)
        {
            var known = vehicles.FirstOrDefault(v => v.VehicleId == id);
            if (known is not null)
            {
                return known;
            }
        }

        var byTrip = vehicles.FirstOrDefault(v => v.TripId == active.TripId);
        if (byTrip is not null)
        {
            return byTrip;
        }

        var today = DateOnly.FromDateTime(DateTime.Now);
        foreach (var vehicle in vehicles.Where(v =>
                     RouteMatcher.Matches(active.RouteShortName, active.RouteId, v.Route, v.RouteId)))
        {
            var match = TripMatcher.Match(data, vehicle, active.RouteId, today)?.Trip;
            if (match?.DirectionId == active.DirectionId)
            {
                return vehicle;
            }
        }

        return null;
    }

    private static int FindNextStopIndex(
        GtfsData data, Trip trip, VehiclePosition vehicle, IReadOnlyList<StopTime> calls)
    {
        var scheduledStop = vehicle.Schedule?.StopId;
        if (!string.IsNullOrEmpty(scheduledStop))
        {
            for (var i = 0; i < calls.Count; i++)
            {
                if (calls[i].StopId == scheduledStop)
                {
                    return i;
                }
            }
        }

        if (trip.ShapeId is { } shapeId && data.Shapes.TryGetValue(shapeId, out var shape) &&
            ShapeMatching.Project(shape, vehicle.Latitude, vehicle.Longitude) is { } projection)
        {
            for (var i = 0; i < calls.Count; i++)
            {
                var stop = data.FindStop(calls[i].StopId);
                if (stop is null)
                {
                    continue;
                }

                if (ShapeMatching.Project(shape, stop.Latitude, stop.Longitude) is { } stopProjection &&
                    stopProjection.AlongMeters >= projection.AlongMeters - 30)
                {
                    return i;
                }
            }
        }

        return calls.Count - 1;
    }

    private static int FindIndex(IReadOnlyList<StopTime> calls, string stopId)
    {
        for (var i = 0; i < calls.Count; i++)
        {
            if (calls[i].StopId == stopId)
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindIndexAfter(IReadOnlyList<StopTime> calls, string stopId, int after)
    {
        for (var i = after + 1; i < calls.Count; i++)
        {
            if (calls[i].StopId == stopId)
            {
                return i;
            }
        }

        return -1;
    }

    private static string OptionKey(CommuteOption option) =>
        $"{option.RouteId}|{option.DirectionId}|{option.BoardingStop.Id}|{option.BoardingDepartureSeconds}";

    private static int WalkMinutes(double meters) =>
        meters < 0 ? 0 : (int)Math.Ceiling(meters / 66.7); // 4 km/h

    private Task PersistAsync(CancellationToken cancellationToken) =>
        Active is null ? Task.CompletedTask : JsonStore.WriteAsync(StorePath, Active, cancellationToken);
}
