using System.Collections.ObjectModel;
using BusPing.Localization;
using BusPing.Models;
using BusPing.Services;
using BusPing.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusPing.ViewModels;

public sealed record RouteOption(string Id, string ShortName, string Label);

/// <summary>A scheduled departure from the boarding stop.</summary>
public sealed record DepartureOption(int Minutes, string Label, string TripId);

public sealed class SelectedDeparture
{
    public int Minutes { get; init; }
    public string Label => $"{Minutes / 60:00}:{Minutes % 60:00}";
}

/// <summary>One stop in the editor's timeline, with selection state.</summary>
public sealed partial class EditorStopViewModel : LocalizedObservableObject
{
    private bool _isBoarding;
    private bool _isAlert;
    private bool _canAlert;

    public EditorStopViewModel(StopTime stopTime, Stop stop, bool isIncoming = false)
    {
        StopTime = stopTime;
        Stop = stop;
        IsIncoming = isIncoming;
        _time = FormatTime(stopTime);
    }

    private string _time;

    public StopTime StopTime { get; }
    public Stop Stop { get; }
    public bool IsIncoming { get; }

    public string Name => Stop.Name;
    public string DisplayName => IsIncoming
        ? $"{Stop.Name}  {Loc.T("Editor_Incoming")}"
        : Stop.Name;

    public bool CanBoard => !IsIncoming;
    public string Time => _time;

    /// <summary>Updates the displayed time to the run the user selected.</summary>
    public void Retime(StopTime stopTime)
    {
        _time = FormatTime(stopTime);
        OnPropertyChanged(nameof(Time));
    }

    private static string FormatTime(StopTime stopTime) =>
        $"{stopTime.Arrival.Hours:00}:{stopTime.Arrival.Minutes:00}";

    public bool IsBoarding
    {
        get => _isBoarding;
        set
        {
            if (SetProperty(ref _isBoarding, value))
            {
                OnPropertyChanged(nameof(BoardingButtonText));
            }
        }
    }

    public bool CanAlert
    {
        get => _canAlert;
        set => SetProperty(ref _canAlert, value);
    }

    public bool IsAlert
    {
        get => _isAlert;
        set
        {
            if (SetProperty(ref _isAlert, value))
            {
                OnPropertyChanged(nameof(AlertButtonText));
            }
        }
    }

    public string BoardingButtonText => IsBoarding
        ? Loc.T("Editor_BoardingSelected")
        : Loc.T("Editor_Boarding");

    public string AlertButtonText => IsAlert
        ? Loc.T("Editor_WarnSelected")
        : Loc.T("Editor_Warn");

    protected override void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(BoardingButtonText));
        OnPropertyChanged(nameof(AlertButtonText));
    }
}

public sealed partial class WatchEditorViewModel : BaseViewModel, IQueryAttributable
{
    private readonly IGtfsService _gtfs;
    private readonly IWatchRepository _repository;
    private readonly ISettingsService _settings;
    private readonly IWatchScheduler _scheduler;

    private GtfsData? _data;
    private Guid? _editingId;
    private WatchRule? _existing;
    private bool _initialized;

    public WatchEditorViewModel(
        IGtfsService gtfs,
        IWatchRepository repository,
        ISettingsService settings,
        IWatchScheduler scheduler)
    {
        _gtfs = gtfs;
        _repository = repository;
        _settings = settings;
        _scheduler = scheduler;

        Title = Loc.T("Editor_AddTitle");
        _leadMinutes = settings.Current.DefaultLeadMinutes;

        // A brand-new watch defaults to a window around the current time, so the
        // user can try it immediately instead of waiting for tomorrow morning.
        var now = DateTimeOffset.Now;
        var startMinutes = Math.Max(0, now.Hour * 60 + now.Minute - 30);
        _startTime = TimeSpan.FromMinutes(startMinutes);
        _endTime = TimeSpan.FromMinutes(Math.Min(23 * 60 + 59, startMinutes + 180));
    }

    public string Title { get; private set; }

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private bool _monday = true;

    [ObservableProperty]
    private bool _tuesday = true;

    [ObservableProperty]
    private bool _wednesday = true;

    [ObservableProperty]
    private bool _thursday = true;

    [ObservableProperty]
    private bool _friday = true;

    [ObservableProperty]
    private bool _saturday;

    [ObservableProperty]
    private bool _sunday;

    [ObservableProperty]
    private RouteOption? _selectedRoute;

    [ObservableProperty]
    private DirectionOption? _selectedDirection;

    [ObservableProperty]
    private TimeSpan _startTime;

    [ObservableProperty]
    private TimeSpan _endTime;

    [ObservableProperty]
    private int _leadMinutes;

    [ObservableProperty]
    private bool _isEditing;

    partial void OnIsEditingChanged(bool value) => OnPropertyChanged(nameof(ShowDelete));

    [ObservableProperty]
    private string _selectionSummary = Loc.T("Editor_SelectionInitial");

    [ObservableProperty]
    private int _currentStep;

    [ObservableProperty]
    private string _stepText = Loc.F("Editor_Step", 1, 5);

    [ObservableProperty]
    private string _summaryRoute = string.Empty;

    [ObservableProperty]
    private string _summaryBoarding = string.Empty;

    [ObservableProperty]
    private string _summaryWarnings = string.Empty;

    [ObservableProperty]
    private string _summaryWhen = string.Empty;

    public bool IsStep0 => CurrentStep == 0;
    public bool IsStep1 => CurrentStep == 1;
    public bool IsStep2 => CurrentStep == 2;
    public bool IsStep3 => CurrentStep == 3;
    public bool IsStep4 => CurrentStep == 4;
    public bool ShowBack => CurrentStep > 0;
    public bool ShowNext => CurrentStep < 4;
    public bool ShowSave => CurrentStep == 4;
    public bool ShowDelete => IsEditing;

    partial void OnCurrentStepChanged(int value)
    {
        StepText = Loc.F("Editor_Step", value + 1, 5);
        OnPropertyChanged(nameof(IsStep0));
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        OnPropertyChanged(nameof(IsStep3));
        OnPropertyChanged(nameof(IsStep4));
        OnPropertyChanged(nameof(ShowBack));
        OnPropertyChanged(nameof(ShowNext));
        OnPropertyChanged(nameof(ShowSave));
        OnPropertyChanged(nameof(ShowDelete));

        if (value == 4)
        {
            BuildSummary();
        }
    }

    [RelayCommand]
    private void Next()
    {
        if (!ValidateStep(CurrentStep))
        {
            return;
        }

        HasError = false;
        StatusMessage = string.Empty;
        CurrentStep = Math.Min(4, CurrentStep + 1);
    }

    [RelayCommand]
    private void Back()
    {
        HasError = false;
        StatusMessage = string.Empty;
        CurrentStep = Math.Max(0, CurrentStep - 1);
    }

    private bool ValidateStep(int step)
    {
        switch (step)
        {
            case 0 when SelectedRoute is null || SelectedDirection is null:
                HasError = true;
                StatusMessage = Loc.T("Editor_PickLineDirectionValidation");
                return false;

            case 1 when _forwardStops.All(s => !s.IsBoarding):
                HasError = true;
                StatusMessage = Loc.T("Editor_SelectBoardingValidation");
                return false;

            case 2 when Stops.All(s => !s.IsAlert):
                HasError = true;
                StatusMessage = Loc.T("Editor_SelectWarningValidation");
                return false;

            case 3 when SelectedDays() == WeekdayFlags.None:
                HasError = true;
                StatusMessage = Loc.T("Editor_SelectDayValidation");
                return false;

            case 3 when SelectedDepartures.Count == 0:
                HasError = true;
                StatusMessage = Loc.T("Editor_AddDepartureValidation");
                return false;

            default:
                return true;
        }
    }

    private void BuildSummary()
    {
        SummaryRoute = SelectedRoute is null || SelectedDirection is null
            ? string.Empty
            : $"{Loc.F("Commute_LineTitle", SelectedRoute.ShortName)} · {SelectedDirection.Label}";

        foreach (var item in _forwardStops.Where(s => s.IsBoarding))
        {
            SummaryBoarding = Loc.F("Watch_BoardAt", item.Name);
        }

        var alerts = Stops.Where(s => s.IsAlert).OrderBy(s => s.StopTime.Sequence).ToList();
        SummaryWarnings = alerts.Count == 0
            ? string.Empty
            : Loc.F("Watch_WarnAt", string.Join(", ", alerts.Select(a => a.Name)));

        var days = SelectedDays();
        var dayText = days == WeekdayFlags.EveryDay
            ? Loc.T("Common_EveryDay")
            : DescribeDays(days);
        var departures = string.Join(", ", SelectedDepartures.Select(d => d.Label));
        SummaryWhen = $"{dayText} · {departures}";
    }

    private static string DescribeDays(WeekdayFlags days)
    {
        var names = new List<string>(7);
        if (days.HasFlag(WeekdayFlags.Monday)) names.Add(Loc.T("Common_Mon"));
        if (days.HasFlag(WeekdayFlags.Tuesday)) names.Add(Loc.T("Common_Tue"));
        if (days.HasFlag(WeekdayFlags.Wednesday)) names.Add(Loc.T("Common_Wed"));
        if (days.HasFlag(WeekdayFlags.Thursday)) names.Add(Loc.T("Common_Thu"));
        if (days.HasFlag(WeekdayFlags.Friday)) names.Add(Loc.T("Common_Fri"));
        if (days.HasFlag(WeekdayFlags.Saturday)) names.Add(Loc.T("Common_Sat"));
        if (days.HasFlag(WeekdayFlags.Sunday)) names.Add(Loc.T("Common_Sun"));
        return string.Join(", ", names);
    }

    [RelayCommand]
    private async Task DeleteWatchAsync()
    {
        if (_existing is null || Shell.Current is not { } shell)
        {
            return;
        }

        if (_settings.Current.ConfirmBeforeDelete &&
            !await shell.DisplayAlertAsync(
                Loc.T("Editor_DeleteConfirmTitle"),
                Loc.F("Editor_DeleteConfirmMessage", _existing.Name),
                Loc.T("Common_Delete"),
                Loc.T("Common_Cancel")))
        {
            return;
        }

        await _repository.DeleteAsync(_existing.Id);
        _scheduler.Cancel(_existing.Id);
        await _scheduler.RescheduleAllAsync();
        await shell.GoToAsync("..");
    }

    [ObservableProperty]
    private DepartureOption? _selectedDepartureOption;

    public ObservableCollection<RouteOption> Routes { get; } = [];

    public ObservableCollection<DirectionOption> Directions { get; } = [];

    public ObservableCollection<EditorStopViewModel> Stops { get; } = [];

    /// <summary>Times the selected line departs from the chosen boarding stop.</summary>
    public ObservableCollection<DepartureOption> AvailableDepartures { get; } = [];

    public ObservableCollection<SelectedDeparture> SelectedDepartures { get; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("watchId", out var value) &&
            Guid.TryParse(value?.ToString(), out var id))
        {
            _editingId = id;
        }
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        IsBusy = true;

        try
        {
            _data = await _gtfs.LoadAsync();

            foreach (var route in _data.Routes.Values
                         .OrderBy(r => r.ShortName, RouteNumberComparer.Instance))
            {
                Routes.Add(new RouteOption(
                    route.Id,
                    route.ShortName,
                    string.IsNullOrWhiteSpace(route.LongName)
                        ? route.ShortName
                        : $"{route.ShortName} · {route.LongName}"));
            }

            if (_editingId is { } id)
            {
                _existing = await _repository.GetAsync(id);
                if (_existing is not null)
                {
                    IsEditing = true;
                    Title = Loc.T("Editor_EditTitle");
                    OnPropertyChanged(nameof(Title));

                    Name = _existing.Name;
                    ApplyDays(_existing.Days);
                    StartTime = TimeSpan.FromMinutes(_existing.WindowStartMinutes);
                    EndTime = TimeSpan.FromMinutes(_existing.WindowEndMinutes);
                    LeadMinutes = _existing.LeadMinutes;

                    SelectedRoute = Routes.FirstOrDefault(r => r.Id == _existing.RouteId);
                }
            }

            SelectedRoute ??= Routes.FirstOrDefault();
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

    partial void OnSelectedRouteChanged(RouteOption? value)
    {
        Directions.Clear();
        Stops.Clear();
        if (value is null || _data is null)
        {
            return;
        }

        foreach (var group in _data.Trips.Values
                     .Where(t => t.RouteId == value.Id)
                     .GroupBy(t => t.DirectionId)
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var firstTrip = group.OrderBy(t => t.Id, StringComparer.Ordinal).First();
            var firstCall = _data.StopTimes(firstTrip.Id).FirstOrDefault();
            var origin = firstCall is null ? string.Empty : _data.FindStop(firstCall.StopId)?.Name ?? string.Empty;
            var label = string.IsNullOrWhiteSpace(firstTrip.Headsign)
                ? Loc.F("Common_DirectionNumber", group.Key)
                : string.IsNullOrEmpty(origin) ||
                  string.Equals(origin, firstTrip.Headsign, StringComparison.OrdinalIgnoreCase)
                    ? firstTrip.Headsign
                    : $"{origin} → {firstTrip.Headsign}";

            Directions.Add(new DirectionOption(group.Key, label, firstTrip));
        }

        SelectedDirection = _existing is not null
            ? Directions.FirstOrDefault(d => d.DirectionId == _existing.DirectionId) ?? Directions.FirstOrDefault()
            : Directions.FirstOrDefault();
    }

    private readonly ObservableCollection<EditorStopViewModel> _forwardStops = [];

    /// <summary>Forward stops only; the incoming run is not a boarding candidate.</summary>
    public ObservableCollection<EditorStopViewModel> BoardingStops => _forwardStops;

    partial void OnSelectedDirectionChanged(DirectionOption? value)
    {
        Stops.Clear();
        _forwardStops.Clear();
        if (value is null || _data is null)
        {
            return;
        }

        foreach (var stopTime in _data.StopTimes(value.FirstTrip.Id))
        {
            if (_data.FindStop(stopTime.StopId) is { } stop)
            {
                _forwardStops.Add(new EditorStopViewModel(stopTime, stop));
            }
        }

        // The bus that will run this trip arrives from the opposite direction.
        // When boarding is near the start, its last stops are useful warnings.
        foreach (var item in BuildIncoming(value.FirstTrip.RouteId, value.DirectionId))
        {
            Stops.Add(item);
        }

        foreach (var item in _forwardStops)
        {
            Stops.Add(item);
        }

        if (_existing is not null)
        {
            var boarding = _forwardStops.FirstOrDefault(s => s.StopTime.Sequence == _existing.BoardingSequence)
                           ?? _forwardStops.FirstOrDefault(s => s.Stop.Id == _existing.BoardingStopId);
            if (boarding is not null)
            {
                SelectBoarding(boarding, notify: false);
            }

            foreach (var alertStop in _existing.AlertStops)
            {
                var item = alertStop.IsIncoming
                    ? Stops.FirstOrDefault(s => s.IsIncoming && s.Stop.Id == alertStop.StopId)
                    : _forwardStops.FirstOrDefault(s =>
                        s.Stop.Id == alertStop.StopId &&
                        s.StopTime.Sequence < (boarding?.StopTime.Sequence ?? int.MaxValue))
                      ?? _forwardStops.FirstOrDefault(s => s.Stop.Id == alertStop.StopId);

                if (item is not null)
                {
                    item.IsAlert = true;
                }
            }

            RefreshSelectionState();
            RestoreDepartures(_existing.DepartureMinutes);
        }
    }

    /// <summary>
    /// Re-selects saved departure times, snapping each to the closest current
    /// schedule entry (the feed changes a few times a year).
    /// </summary>
    private void RestoreDepartures(IReadOnlyList<int> saved)
    {
        foreach (var minute in saved)
        {
            var option = AvailableDepartures.FirstOrDefault(o => o.Minutes == minute)
                         ?? AvailableDepartures
                             .OrderBy(o => Math.Abs(o.Minutes - minute))
                             .FirstOrDefault();

            if (option is null || Math.Abs(option.Minutes - minute) > 30)
            {
                continue;
            }

            if (SelectedDepartures.All(d => d.Minutes != option.Minutes))
            {
                SelectedDepartures.Add(new SelectedDeparture { Minutes = option.Minutes });
            }
        }

        ResortDepartures();

        if (SelectedDepartures.Count > 0 &&
            AvailableDepartures.FirstOrDefault(o => o.Minutes == SelectedDepartures[0].Minutes) is { } first)
        {
            RetimeTimeline(first.TripId);
        }
    }

    /// <summary>Last three calls of the opposite run before its terminus.</summary>
    private List<EditorStopViewModel> BuildIncoming(string routeId, string directionId)
    {
        var result = new List<EditorStopViewModel>();
        if (_data is null)
        {
            return result;
        }

        var opposite = _data.Trips.Values
            .Where(t => t.RouteId == routeId && t.DirectionId != directionId)
            .OrderByDescending(t => _data.StopTimes(t.Id).Count)
            .FirstOrDefault();

        if (opposite is null)
        {
            return result;
        }

        var calls = _data.StopTimes(opposite.Id);
        if (calls.Count <= 1)
        {
            return result;
        }

        foreach (var call in calls.Take(calls.Count - 1).TakeLast(3))
        {
            if (_data.FindStop(call.StopId) is { } stop)
            {
                result.Add(new EditorStopViewModel(call, stop, isIncoming: true));
            }
        }

        return result;
    }

    [RelayCommand]
    private void SelectBoarding(EditorStopViewModel? stop) => SelectBoarding(stop, notify: true);

    private void SelectBoarding(EditorStopViewModel? stop, bool notify)
    {
        if (stop is null || stop.IsIncoming)
        {
            return;
        }

        if (notify)
        {
            SelectedDepartures.Clear();
        }

        foreach (var item in _forwardStops)
        {
            item.IsBoarding = item == stop;
            if (item.StopTime.Sequence >= stop.StopTime.Sequence)
            {
                item.IsAlert = false;
            }
        }

        BuildDepartures(stop);
        RefreshSelectionState();

        if (notify)
        {
            SelectionSummary = Loc.F("Editor_BoardingAt", stop.Name, stop.Time);
        }
    }

    private void BuildDepartures(EditorStopViewModel boarding)
    {
        AvailableDepartures.Clear();
        SelectedDepartureOption = null;

        if (_data is null || SelectedRoute is null || SelectedDirection is null)
        {
            return;
        }

        var byTime = new SortedDictionary<int, DepartureOption>();
        foreach (var trip in _data.Trips.Values.Where(t =>
                     t.RouteId == SelectedRoute.Id &&
                     t.DirectionId == SelectedDirection.DirectionId))
        {
            var call = FindCall(_data.StopTimes(trip.Id), boarding.Stop.Id, boarding.StopTime.Sequence);
            if (call is null || call.DepartureSeconds <= 0)
            {
                continue;
            }

            var minutes = call.DepartureSeconds / 60 % (24 * 60);
            byTime.TryAdd(minutes, new DepartureOption(
                minutes, $"{minutes / 60:00}:{minutes % 60:00}", trip.Id));
        }

        foreach (var option in byTime.Values)
        {
            AvailableDepartures.Add(option);
        }

        SelectedDepartureOption = AvailableDepartures.FirstOrDefault();
    }

    private static StopTime? FindCall(
        IReadOnlyList<StopTime> calls, string stopId, int preferredSequence)
    {
        return calls
            .Where(c => c.StopId == stopId)
            .OrderBy(c => Math.Abs(c.Sequence - preferredSequence))
            .ThenBy(c => c.Sequence)
            .FirstOrDefault();
    }

    [RelayCommand]
    private void AddDeparture()
    {
        if (SelectedDepartureOption is not { } option ||
            SelectedDepartures.Any(d => d.Minutes == option.Minutes))
        {
            return;
        }

        SelectedDepartures.Add(new SelectedDeparture { Minutes = option.Minutes });
        ResortDepartures();

        if (SelectedDepartures.Count == 1)
        {
            RetimeTimeline(option.TripId);
        }

        HasError = false;
        StatusMessage = string.Empty;
    }

    [RelayCommand]
    private void RemoveDeparture(SelectedDeparture? departure)
    {
        if (departure is null)
        {
            return;
        }

        SelectedDepartures.Remove(departure);
        ResortDepartures();

        if (SelectedDepartures.Count > 0 &&
            AvailableDepartures.FirstOrDefault(o => o.Minutes == SelectedDepartures[0].Minutes) is { } first)
        {
            RetimeTimeline(first.TripId);
        }
    }

    private void ResortDepartures()
    {
        var sorted = SelectedDepartures.OrderBy(d => d.Minutes).ToList();
        SelectedDepartures.Clear();
        foreach (var item in sorted)
        {
            SelectedDepartures.Add(item);
        }
    }

    /// <summary>Shows stop times for the selected run instead of the first one.</summary>
    private void RetimeTimeline(string tripId)
    {
        if (_data is null)
        {
            return;
        }

        var calls = _data.StopTimes(tripId);
        for (var i = 0; i < _forwardStops.Count && i < calls.Count; i++)
        {
            _forwardStops[i].Retime(calls[i]);
        }
    }

    [RelayCommand]
    private void ToggleAlert(EditorStopViewModel? stop)
    {
        if (stop is null)
        {
            return;
        }

        var boarding = _forwardStops.FirstOrDefault(s => s.IsBoarding);
        if (boarding is null)
        {
            HasError = true;
            StatusMessage = Loc.T("Editor_ChooseBoardingFirst");
            return;
        }

        if (stop.IsIncoming)
        {
            if (_forwardStops.IndexOf(boarding) >= 3)
            {
                HasError = true;
                StatusMessage = Loc.T("Editor_IncomingFirstThree");
                return;
            }
        }
        else if (stop.StopTime.Sequence >= boarding.StopTime.Sequence)
        {
            HasError = true;
            StatusMessage = Loc.T("Editor_WarningsBeforeBoarding");
            return;
        }

        stop.IsAlert = !stop.IsAlert;
        HasError = false;
        StatusMessage = string.Empty;
        RefreshSelectionState();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var boarding = Stops.FirstOrDefault(s => s.IsBoarding);
        var alerts = Stops.Where(s => s.IsAlert).OrderBy(s => s.StopTime.Sequence).ToList();

        if (SelectedRoute is null || SelectedDirection is null)
        {
            HasError = true;
            StatusMessage = Loc.T("Editor_SelectLineDirection");
            return;
        }

        if (boarding is null)
        {
            HasError = true;
            StatusMessage = Loc.T("Editor_SelectBoarding");
            return;
        }

        if (alerts.Count == 0)
        {
            HasError = true;
            StatusMessage = Loc.T("Editor_SelectWarningValidation");
            return;
        }

        if (SelectedDepartures.Count == 0)
        {
            HasError = true;
            StatusMessage = Loc.T("Editor_SelectDeparture");
            return;
        }

        var watch = _existing ?? new WatchRule();
        var customName = !string.IsNullOrWhiteSpace(Name);
        watch.NameIsCustom = customName;
        watch.Name = customName
            ? Name.Trim()
            : Loc.F("Commute_LineTo", SelectedRoute.ShortName,
                SelectedDirection.Label.TrimStart('→', ' '));
        watch.RouteId = SelectedRoute.Id;
        watch.RouteShortName = SelectedRoute.ShortName;
        watch.DirectionId = SelectedDirection.DirectionId;
        watch.Headsign = SelectedDirection.FirstTrip.Headsign;
        watch.OriginStopName = _data is not null
            ? _data.FindStop(_data.StopTimes(SelectedDirection.FirstTrip.Id).FirstOrDefault()?.StopId ?? string.Empty)?.Name
              ?? string.Empty
            : string.Empty;
        watch.BoardingStopId = boarding.Stop.Id;
        watch.BoardingStopName = boarding.Name;
        watch.BoardingSequence = boarding.StopTime.Sequence;
        watch.Days = SelectedDays();
        watch.DepartureMinutes = SelectedDepartures
            .Select(d => d.Minutes)
            .OrderBy(m => m)
            .ToList();

        // Keep the legacy window in sync for display and older builds.
        watch.WindowStartMinutes = Math.Max(0, watch.DepartureMinutes[0] - 45);
        watch.WindowEndMinutes = Math.Min(1439, watch.DepartureMinutes[^1] + 90);
        watch.LeadMinutes = LeadMinutes;
        watch.AlertStops = alerts
            .Select((item, index) => new WatchAlertStop
            {
                StopId = item.Stop.Id,
                StopName = item.Name,
                StopSequence = item.StopTime.Sequence,
                TriggerMode = TriggerMode.AtStop,
                MinutesBefore = LeadMinutes,
                StopsBefore = 2,
                IsIncoming = item.IsIncoming,
            })
            .ToList();

        await _repository.UpsertAsync(watch);
        await _scheduler.RescheduleAllAsync();
        StatusMessage = Loc.T("Editor_WatchSaved");
        HasError = false;
        await Shell.Current.GoToAsync("..");
    }

    private void RefreshSelectionState()
    {
        var boarding = _forwardStops.FirstOrDefault(s => s.IsBoarding);
        var boardingIndex = boarding is null ? -1 : _forwardStops.IndexOf(boarding);

        foreach (var item in Stops)
        {
            item.CanAlert = item.IsIncoming
                ? boardingIndex is >= 0 and < 3
                : boarding is not null && item.StopTime.Sequence < boarding.StopTime.Sequence;

            if (!item.CanAlert)
            {
                item.IsAlert = false;
            }
        }

        if (boarding is not null)
        {
            var count = Stops.Count(s => s.IsAlert);
            SelectionSummary = Loc.F(
                "Editor_BoardingSummary",
                boarding.Name,
                Loc.Count(count, "Noun_WarningStop_One", "Noun_WarningStop_Many"));
        }
    }

    private void ApplyDays(WeekdayFlags days)
    {
        Monday = days.HasFlag(WeekdayFlags.Monday);
        Tuesday = days.HasFlag(WeekdayFlags.Tuesday);
        Wednesday = days.HasFlag(WeekdayFlags.Wednesday);
        Thursday = days.HasFlag(WeekdayFlags.Thursday);
        Friday = days.HasFlag(WeekdayFlags.Friday);
        Saturday = days.HasFlag(WeekdayFlags.Saturday);
        Sunday = days.HasFlag(WeekdayFlags.Sunday);
    }

    private WeekdayFlags SelectedDays()
    {
        var days = WeekdayFlags.None;
        if (Monday) days |= WeekdayFlags.Monday;
        if (Tuesday) days |= WeekdayFlags.Tuesday;
        if (Wednesday) days |= WeekdayFlags.Wednesday;
        if (Thursday) days |= WeekdayFlags.Thursday;
        if (Friday) days |= WeekdayFlags.Friday;
        if (Saturday) days |= WeekdayFlags.Saturday;
        if (Sunday) days |= WeekdayFlags.Sunday;
        return days;
    }
}
