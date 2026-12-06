using System.Collections.ObjectModel;
using BusPing.Localization;
using BusPing.Models;
using BusPing.Services;
using BusPing.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;

namespace BusPing.ViewModels;

public sealed record StopChoiceItem(Stop Stop, string Detail);

public sealed partial class CommuteViewModel : BaseViewModel
{
    private const double MaxWalkMeters = 1000;

    private readonly IGtfsService _gtfs;
    private readonly ICommuteService _commute;
    private readonly ILocationProvider _location;
    private readonly IWatchHost _host;
    private readonly IServiceProvider _services;

    private GtfsData? _data;
    private LocationPoint? _originPoint;
    private Stop? _lastManualFrom;
    private Stop? _lastTo;
    private bool _suppressTextSearch;
    private IReadOnlyList<CommuteOption> _options = [];

    public CommuteViewModel(
        IGtfsService gtfs,
        ICommuteService commute,
        ILocationProvider location,
        IWatchHost host,
        IServiceProvider services)
    {
        _gtfs = gtfs;
        _commute = commute;
        _location = location;
        _host = host;
        _services = services;
        Title = Loc.T("Commute_Title");
        _commute.Changed += OnCommuteChanged;
    }

    public string Title { get; }

    [ObservableProperty]
    private string _fromText = string.Empty;

    [ObservableProperty]
    private string _toText = string.Empty;

    [ObservableProperty]
    private Stop? _selectedFrom;

    [ObservableProperty]
    private Stop? _selectedTo;

    [ObservableProperty]
    private bool _hasLocation;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isWaiting;

    [ObservableProperty]
    private bool _isOnboard;

    [ObservableProperty]
    private bool _isLoadingOptions;

    [ObservableProperty]
    private string _activeTitle = string.Empty;

    [ObservableProperty]
    private string _activeStatus = string.Empty;

    [ObservableProperty]
    private string _activeDetail = string.Empty;

    [ObservableProperty]
    private string _activeWalk = string.Empty;

    public ObservableCollection<StopChoiceItem> NearestStops { get; } = [];
    public ObservableCollection<StopChoiceItem> FromResults { get; } = [];
    public ObservableCollection<StopChoiceItem> ToResults { get; } = [];
    public ObservableCollection<CommuteOptionItem> Options { get; } = [];

    public bool ShowNearest => HasLocation && NearestStops.Count > 0 && FromResults.Count == 0;
    public bool ShowNoNearest => !HasLocation && FromResults.Count == 0;
    public bool ShowFromResults => FromResults.Count > 0;
    public bool ShowToResults => ToResults.Count > 0;
    public bool HasOptions => Options.Count > 0;
    public bool ShowNoOptions => SelectedFrom is not null && SelectedTo is not null && !IsLoadingOptions && Options.Count == 0;

    public bool IsPlanning => !IsActive;

    protected override void RefreshLocalizedText()
    {
        base.RefreshLocalizedText();

        if (_originPoint is not null)
        {
            RebuildNearest(_originPoint);
        }

        UpdateActiveState();
    }

    partial void OnIsActiveChanged(bool value) => OnPropertyChanged(nameof(IsPlanning));

    partial void OnHasLocationChanged(bool value) => NotifyPlanState();

    partial void OnIsLoadingOptionsChanged(bool value) => NotifyPlanState();

    public async Task InitializeAsync()
    {
        if (_data is null)
        {
            IsBusy = true;
            try
            {
                _data = await _gtfs.LoadAsync();
                await _commute.RestoreAsync();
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

        UpdateActiveState();

        if (_originPoint is null)
        {
            _originPoint = await _location.GetCurrentAsync();
            HasLocation = _originPoint is not null;
        }

        if (HasLocation && _originPoint is not null && _data is not null)
        {
            RebuildNearest(_originPoint);
        }

        if (_lastManualFrom is { } from)
        {
            ApplyFrom(from);
        }
        else if (HasLocation && NearestStops.Count > 0)
        {
            ApplyFrom(NearestStops[0].Stop);
        }

        if (_lastTo is { } to)
        {
            ApplyTo(to);
        }

        NotifyPlanState();
    }

    private void RebuildNearest(LocationPoint point)
    {
        NearestStops.Clear();
        if (_data is null)
        {
            return;
        }

        var origin = new VehiclePosition
        {
            VehicleId = "origin",
            Latitude = point.Latitude,
            Longitude = point.Longitude,
        };

        foreach (var stop in _data.Stops.Values
                     .Select(s => (stop: s, distance: Geo.DistanceMeters(s, origin)))
                     .Where(x => x.distance <= MaxWalkMeters)
                     .OrderBy(x => x.distance)
                     .Take(3))
        {
            var minutes = Math.Max(1, (int)Math.Ceiling(stop.distance / 66.7));
            NearestStops.Add(new StopChoiceItem(
                stop.stop,
                Loc.F("Commute_WalkMinutes", minutes) + $" · {stop.distance:0} m"));
        }
    }

    partial void OnFromTextChanged(string value)
    {
        if (_suppressTextSearch || _data is null)
        {
            return;
        }

        SelectedFrom = null;
        FromResults.Clear();
        _options = [];
        RebuildOptions();

        var query = SearchText.Fold(value);
        if (query.Length < 2)
        {
            NotifyPlanState();
            return;
        }

        foreach (var stop in _data.Stops.Values
                     .Where(s => SearchText.Fold(s.Name).Contains(query, StringComparison.Ordinal))
                     .OrderBy(s => s.Name)
                     .Take(8))
        {
            FromResults.Add(new StopChoiceItem(stop, "Stop"));
        }

        NotifyPlanState();
    }

    partial void OnToTextChanged(string value)
    {
        if (_suppressTextSearch || _data is null)
        {
            return;
        }

        SelectedTo = null;
        ToResults.Clear();
        _options = [];
        RebuildOptions();

        var query = SearchText.Fold(value);
        if (query.Length < 2)
        {
            NotifyPlanState();
            return;
        }

        foreach (var stop in _data.Stops.Values
                     .Where(s => SearchText.Fold(s.Name).Contains(query, StringComparison.Ordinal))
                     .OrderBy(s => s.Name)
                     .Take(8))
        {
            ToResults.Add(new StopChoiceItem(stop, "Stop"));
        }

        NotifyPlanState();
    }

    [RelayCommand]
    private void SelectNearest(StopChoiceItem? item)
    {
        if (item is not null)
        {
            ApplyFrom(item.Stop);
            _lastManualFrom = item.Stop;
        }
    }

    [RelayCommand]
    private void SelectFromResult(StopChoiceItem? item)
    {
        if (item is not null)
        {
            ApplyFrom(item.Stop);
            _lastManualFrom = item.Stop;
        }
    }

    [RelayCommand]
    private void SelectToResult(StopChoiceItem? item)
    {
        if (item is not null)
        {
            ApplyTo(item.Stop);
            _lastTo = item.Stop;
        }
    }

    private void ApplyFrom(Stop stop)
    {
        _suppressTextSearch = true;
        SelectedFrom = stop;
        FromText = stop.Name;
        FromResults.Clear();
        _suppressTextSearch = false;
        _ = LoadOptionsAsync();
    }

    private void ApplyTo(Stop stop)
    {
        _suppressTextSearch = true;
        SelectedTo = stop;
        ToText = stop.Name;
        ToResults.Clear();
        _suppressTextSearch = false;
        _ = LoadOptionsAsync();
    }

    private void RebuildOptions()
    {
        Options.Clear();
        foreach (var option in _options)
        {
            Options.Add(new CommuteOptionItem(option));
        }

        NotifyPlanState();
    }

    private async Task LoadOptionsAsync()
    {
        if (_data is null || SelectedFrom is not { } from || SelectedTo is not { } to ||
            from.Id == to.Id)
        {
            _options = [];
            RebuildOptions();
            return;
        }

        IsLoadingOptions = true;
        NotifyPlanState();

        try
        {
            // -1 means the walking distance cannot be measured because the
            // user denied location or picked a stop without an origin fix.
            var meters = _originPoint is null
                ? -1
                : Geo.DistanceMeters(from, new VehiclePosition
                {
                    VehicleId = "origin",
                    Latitude = _originPoint.Latitude,
                    Longitude = _originPoint.Longitude,
                });

            _options = await _commute.FindOptionsAsync([new StopDistance(from, meters)], to);
            RebuildOptions();
            HasError = false;
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = ex.Message;
        }
        finally
        {
            IsLoadingOptions = false;
            NotifyPlanState();
        }
    }

    [RelayCommand]
    private void ToggleOption(CommuteOptionItem? item)
    {
        if (item is null)
        {
            return;
        }

        var expand = !item.IsExpanded;
        foreach (var option in Options)
        {
            option.IsExpanded = false;
        }

        item.IsExpanded = expand;
    }

    [RelayCommand]
    private async Task StartCommuteAsync(CommuteOptionItem? item)
    {
        if (item is null)
        {
            return;
        }

        // Start the service first so the ongoing commute notification can take
        // over the foreground-service notification immediately.
        await _host.StartAsync();
        await _commute.StartAsync(item.Option);
        _options = [];
        RebuildOptions();
        UpdateActiveState();
    }

    [RelayCommand]
    private async Task ConfirmBoardingAsync()
    {
        if (_commute.Active is { } active)
        {
            await _commute.ConfirmBoardingAsync(active.Id);
            UpdateActiveState();
        }
    }

    [RelayCommand]
    private async Task CancelCommuteAsync()
    {
        await _commute.CancelAsync();
        UpdateActiveState();
        await LoadOptionsAsync();
    }

    [RelayCommand]
    private async Task OpenFromMapAsync()
    {
        var stop = await PickStopOnMapAsync();
        if (stop is not null)
        {
            ApplyFrom(stop);
            _lastManualFrom = stop;
        }
    }

    [RelayCommand]
    private async Task OpenToMapAsync()
    {
        var stop = await PickStopOnMapAsync();
        if (stop is not null)
        {
            ApplyTo(stop);
            _lastTo = stop;
        }
    }

    private async Task<Stop?> PickStopOnMapAsync()
    {
        var page = _services.GetRequiredService<Views.StopMapPage>();
        await Shell.Current.Navigation.PushModalAsync(page);
        return await page.PickAsync();
    }

    [RelayCommand]
    private async Task RefreshOptionsAsync() => await LoadOptionsAsync();

    private void OnCommuteChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(UpdateActiveState);

    private void UpdateActiveState()
    {
        var active = _commute.Active;
        IsActive = active is not null;
        IsWaiting = active?.State == CommuteState.Waiting;
        IsOnboard = active?.State == CommuteState.Onboard;

        if (active is null)
        {
            ActiveTitle = string.Empty;
            ActiveStatus = string.Empty;
            ActiveDetail = string.Empty;
            ActiveWalk = string.Empty;
            NotifyPlanState();
            return;
        }

        ActiveTitle = Loc.F("Commute_LineTo", active.RouteShortName, active.DestinationStopName);
        ActiveDetail = Loc.F(
            "Commute_ActiveDetail", active.BoardingStopName, active.DestinationStopName);

        var walkMinutes = (int)Math.Ceiling(active.BoardingWalkMeters / 66.7);
        ActiveWalk = active.BoardingWalkMeters < 0
            ? Loc.T("Commute_WalkUnavailable")
            : active.BoardingWalkMeters > 5
                ? Loc.F("Commute_WalkToStop", Math.Max(1, walkMinutes), $"{active.BoardingWalkMeters:0}")
                : Loc.T("Commute_AtBoarding");

        if (active.State == CommuteState.Waiting)
        {
            ActiveStatus = _commute.Status is { IsStale: true }
                ? Loc.T("Commute_LiveUnavailable")
                : _commute.Status?.EtaMinutes is { } eta
                    ? Loc.F("Commute_BusIn", $"{Math.Max(0, eta):0}")
                    : Loc.T("Commute_LocatingBus");
        }
        else
        {
            ActiveStatus = _commute.Status is { IsStale: true }
                ? Loc.T("Commute_LiveUnavailableShort")
                : _commute.Status?.StopsRemaining is { } stops
                    ? Loc.F(
                        "Commute_StopsUntil",
                        Loc.Count(stops, "Noun_Stop_One", "Noun_Stop_Many"),
                        active.DestinationStopName)
                    : Loc.T("Commute_Updating");
        }

        NotifyPlanState();
    }

    private void NotifyPlanState()
    {
        OnPropertyChanged(nameof(ShowNearest));
        OnPropertyChanged(nameof(ShowNoNearest));
        OnPropertyChanged(nameof(ShowFromResults));
        OnPropertyChanged(nameof(ShowToResults));
        OnPropertyChanged(nameof(HasOptions));
        OnPropertyChanged(nameof(ShowNoOptions));
    }
}
