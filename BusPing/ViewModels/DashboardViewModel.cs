using System.Collections.ObjectModel;
using BusPing.Localization;
using BusPing.Models;
using BusPing.Services;
using BusPing.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusPing.ViewModels;

public sealed partial class DashboardViewModel : BaseViewModel
{
    private readonly IGtfsService _gtfs;
    private readonly ILiveVehicleService _live;
    private readonly IWatchRepository _watches;
    private readonly IWatchHost _host;
    private readonly IWatchScheduleSynchronizer _scheduleSync;
    private readonly IWatchScheduler _scheduler;
    private readonly IBatteryOptimizationService _battery;
    private readonly IAlertEngine _engine;
    private readonly ISettingsService _settings;
    private List<WatchRule> _rules = [];

    public DashboardViewModel(
        IGtfsService gtfs,
        ILiveVehicleService live,
        IWatchRepository watches,
        IWatchHost host,
        IWatchScheduleSynchronizer scheduleSync,
        IWatchScheduler scheduler,
        IBatteryOptimizationService battery,
        IAlertEngine engine,
        ISettingsService settings)
    {
        _gtfs = gtfs;
        _live = live;
        _watches = watches;
        _host = host;
        _scheduleSync = scheduleSync;
        _scheduler = scheduler;
        _battery = battery;
        _engine = engine;
        _settings = settings;
        Title = Loc.T("Tab_Home");
        _isWatching = host.IsRunning;
        _engine.EvaluationsUpdated += OnEvaluationsUpdated;
        _settings.Changed += OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(RebuildCards);

    public string Title { get; }

    [ObservableProperty]
    private string _scheduleStatus = Loc.T("Dashboard_ScheduleNotLoaded");

    [ObservableProperty]
    private string _liveStatus = Loc.T("Dashboard_LiveNotLoaded");

    [ObservableProperty]
    private int _vehicleCount;

    [ObservableProperty]
    private string _vehicleCountText = Loc.F(
        "Dashboard_VehiclesOnRoad",
        Loc.Count(0, "Noun_Vehicle_One", "Noun_Vehicle_Many"));

    partial void OnVehicleCountChanged(int value) =>
        VehicleCountText = Loc.F(
            "Dashboard_VehiclesOnRoad",
            Loc.Count(value, "Noun_Vehicle_One", "Noun_Vehicle_Many"));

    [ObservableProperty]
    private int _activeWatchCount;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _isWatching;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private bool _showBatteryWarning;

    [ObservableProperty]
    private string _batteryWarningText = Loc.T("Dashboard_BatteryWarning");

    public bool IsNotWatching => !IsWatching;

    public string WatchingText => IsWatching
        ? Loc.T("Dashboard_WatchingOn")
        : Loc.T("Dashboard_WatchingOff");

    partial void OnIsWatchingChanged(bool value)
    {
        OnPropertyChanged(nameof(WatchingText));
        OnPropertyChanged(nameof(IsNotWatching));
    }

    public ObservableCollection<DashboardWatchCard> Watches { get; } = [];

    protected override void RefreshLocalizedText()
    {
        BatteryWarningText = Loc.T("Dashboard_BatteryWarning");
        VehicleCountText = Loc.F(
            "Dashboard_VehiclesOnRoad",
            Loc.Count(VehicleCount, "Noun_Vehicle_One", "Noun_Vehicle_Many"));
        ScheduleStatus = _gtfs.Current is { } data
            ? Loc.F(
                "Dashboard_ScheduleCount",
                Loc.Count(data.Routes.Count, "Noun_Line_One", "Noun_Line_Many"),
                Loc.Count(data.Stops.Count, "Noun_Stop_One", "Noun_Stop_Many"))
            : Loc.T("Dashboard_ScheduleNotLoaded");
        UpdateLiveStatusText();
        RebuildCards();
        base.RefreshLocalizedText();
    }

    private void UpdateLiveStatusText()
    {
        if (_live.LastUpdated is null && !_live.IsStale)
        {
            LiveStatus = Loc.T("Dashboard_LiveNotLoaded");
            return;
        }

        LiveStatus = _live.IsStale
            ? Loc.F(
                "Dashboard_LiveStale",
                Loc.Count(VehicleCount, "Noun_CachedVehicle_One", "Noun_CachedVehicle_Many"))
            : Loc.F(
                "Dashboard_LiveSeen",
                Loc.Count(VehicleCount, "Noun_VehicleSeen_One", "Noun_VehicleSeen_Many"),
                _live.LastUpdated?.ToString("HH:mm:ss") ?? "--:--:--");
    }

    private void OnEvaluationsUpdated(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(() =>
        {
            IsWatching = _host.IsRunning;
            RebuildCards();
        });

    private void RebuildCards()
    {
        var now = DateTimeOffset.Now;
        var running = _host.IsRunning;

        Watches.Clear();
        foreach (var rule in _rules
                     .Where(r => r.Enabled)
                     .OrderBy(r => NextDepartureAt(r, now) ?? DateTimeOffset.MaxValue)
                     .ThenBy(r => r.RouteShortName, RouteNumberComparer.Instance))
        {
            Watches.Add(new DashboardWatchCard(
                rule,
                OriginFor(rule),
                _engine.Evaluations.GetValueOrDefault(rule.Id),
                running,
                now,
                _settings.Current.DeveloperModeUnlocked));
        }
    }

    /// <summary>Next departure as an instant, used to sort the dashboard.</summary>
    private static DateTimeOffset? NextDepartureAt(WatchRule watch, DateTimeOffset now)
    {
        if (watch.DepartureMinutes.Count == 0)
        {
            return null;
        }

        var local = now.ToLocalTime();

        for (var offset = 0; offset <= 7; offset++)
        {
            var date = local.Date.AddDays(offset);
            if (!RunsOn(watch.Days, date.DayOfWeek))
            {
                continue;
            }

            foreach (var departure in watch.DepartureMinutes.Order())
            {
                var candidate = new DateTimeOffset(
                    DateTime.SpecifyKind(date.AddMinutes(departure), DateTimeKind.Local));

                if (candidate >= local)
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static bool RunsOn(WeekdayFlags days, DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => days.HasFlag(WeekdayFlags.Monday),
        DayOfWeek.Tuesday => days.HasFlag(WeekdayFlags.Tuesday),
        DayOfWeek.Wednesday => days.HasFlag(WeekdayFlags.Wednesday),
        DayOfWeek.Thursday => days.HasFlag(WeekdayFlags.Thursday),
        DayOfWeek.Friday => days.HasFlag(WeekdayFlags.Friday),
        DayOfWeek.Saturday => days.HasFlag(WeekdayFlags.Saturday),
        _ => days.HasFlag(WeekdayFlags.Sunday),
    };

    /// <summary>First stop of the direction, falling back to the saved value.</summary>
    private string? OriginFor(WatchRule watch)
    {
        if (!string.IsNullOrWhiteSpace(watch.OriginStopName))
        {
            return watch.OriginStopName;
        }

        var data = _gtfs.Current;
        if (data is null)
        {
            return null;
        }

        var trip = data.Trips.Values.FirstOrDefault(t =>
            t.RouteId == watch.RouteId && t.DirectionId == watch.DirectionId);
        var first = trip is null ? null : data.StopTimes(trip.Id).FirstOrDefault();
        return first is null ? null : data.FindStop(first.StopId)?.Name;
    }

    public async Task InitializeAsync()
    {
        await LoadScheduleAsync();
        var snapped = await _scheduleSync.SnapToCurrentScheduleAsync();
        if (snapped > 0)
        {
            StatusMessage = Loc.F(
                "Dashboard_Snapped",
                Loc.Count(snapped, "Noun_WatchSchedule_One", "Noun_WatchSchedule_Many"));
        }

        await RefreshAsync();
        await _scheduler.RescheduleAllAsync();
        ShowBatteryWarning = !_battery.IsExempt;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        IsRefreshing = true;
        HasError = false;

        try
        {
            var rules = await _watches.GetAllAsync();
            _rules = rules.ToList();
            RebuildCards();

            ActiveWatchCount = rules.Count(r => r.Enabled);
            IsEmpty = rules.Count == 0;
            IsWatching = _host.IsRunning;

            var vehicles = await _live.GetVehiclesAsync();
            VehicleCount = vehicles.Count;
            VehicleCountText = Loc.F(
                "Dashboard_VehiclesOnRoad",
                Loc.Count(VehicleCount, "Noun_Vehicle_One", "Noun_Vehicle_Many"));
            UpdateLiveStatusText();

            HasError = _live.LastError is not null;
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private async Task StartWatchingAsync()
    {
        try
        {
            await _host.StartAsync();

            // The service starts asynchronously; give Android a moment before
            // deciding whether the start failed.
            for (var attempt = 0; attempt < 25 && !_host.IsRunning; attempt++)
            {
                await Task.Delay(100);
            }

            IsWatching = _host.IsRunning;
            RebuildCards();
            StatusMessage = IsWatching
                ? Loc.T("Dashboard_WatchingStarted")
                : Loc.T("Dashboard_WatchingStartFailed");
            HasError = !IsWatching;
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task StopWatchingAsync()
    {
        await _host.StopAsync();

        for (var attempt = 0; attempt < 25 && _host.IsRunning; attempt++)
        {
            await Task.Delay(100);
        }

        IsWatching = _host.IsRunning;
        RebuildCards();
        StatusMessage = Loc.T("Dashboard_WatchingStopped");
        HasError = false;
    }

    private async Task LoadScheduleAsync()
    {
        try
        {
            ScheduleStatus = Loc.T("Dashboard_LoadingSchedule");
            var data = await _gtfs.LoadAsync();
            ScheduleStatus = Loc.F(
                "Dashboard_ScheduleCount",
                Loc.Count(data.Routes.Count, "Noun_Line_One", "Noun_Line_Many"),
                Loc.Count(data.Stops.Count, "Noun_Stop_One", "Noun_Stop_Many"));
        }
        catch (Exception ex)
        {
            ScheduleStatus = Loc.T("Dashboard_ScheduleUnavailable");
            HasError = true;
            StatusMessage = ex.Message;
        }
    }
}
