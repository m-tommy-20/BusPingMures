using BusPing.Localization;
using BusPing.Models;
using BusPing.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Maui.Graphics;

namespace BusPing.ViewModels;

/// <summary>
/// Base for view models and item wrappers whose displayed text is localized.
/// The weak subscription lives in Loc, so short-lived items do not leak.
/// </summary>
public abstract class LocalizedObservableObject : ObservableObject
{
    protected LocalizedObservableObject()
    {
        Loc.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => RefreshLocalizedText();

    /// <summary>Re-evaluates the properties whose text depends on the language.</summary>
    protected virtual void RefreshLocalizedText() => OnPropertyChanged(string.Empty);
}

public abstract partial class BaseViewModel : LocalizedObservableObject
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _hasError;
}

/// <summary>A direction of a route with its origin/destination label.</summary>
public sealed record DirectionOption(string DirectionId, string Label, Trip FirstTrip);

/// <summary>Display wrapper for a route in the routes list.</summary>
public sealed class RouteItemViewModel : LocalizedObservableObject
{
    public RouteItemViewModel(
        Route route, int tripCount, int stopCount, IReadOnlyList<string> stopNames)
    {
        Route = route;
        TripCount = tripCount;
        StopCount = stopCount;
        StopNames = stopNames;
    }

    public Route Route { get; }
    public int TripCount { get; }
    public int StopCount { get; }
    public IReadOnlyList<string> StopNames { get; }

    private string SearchName =>
        _searchName ??= SearchText.Fold($"{Route.ShortName} {Route.LongName}");

    private List<string>? _foldedStops;
    private string? _searchName;

    private IReadOnlyList<string> FoldedStops =>
        _foldedStops ??= StopNames.Select(SearchText.Fold).Where(s => s.Length > 0).ToList();

    /// <summary>Query must already be folded with <see cref="SearchText.Fold"/>.</summary>
    public bool Matches(string foldedQuery) =>
        SearchName.Contains(foldedQuery, StringComparison.Ordinal) ||
        FoldedStops.Any(name => name.Contains(foldedQuery, StringComparison.Ordinal));

    public string Title => Route.ShortName;
    public string Subtitle => string.IsNullOrWhiteSpace(Route.LongName)
        ? Loc.Count(TripCount, "Noun_Trip_One", "Noun_Trip_Many")
        : Route.LongName;

    public string Detail => Loc.F(
        "Routes_Detail",
        Loc.Count(TripCount, "Noun_ScheduledTrip_One", "Noun_ScheduledTrip_Many"),
        Loc.Count(StopCount, "Noun_Stop_One", "Noun_Stop_Many"));

    protected override void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(Detail));
    }
}

/// <summary>Display wrapper for one scheduled call inside a direction's timeline.</summary>
public sealed class TimelineStopViewModel
{
    public TimelineStopViewModel(StopTime stopTime, Stop stop)
    {
        StopTime = stopTime;
        Stop = stop;
    }

    public StopTime StopTime { get; }
    public Stop Stop { get; }

    public string Name => Stop.Name;
    public string Time => $"{StopTime.Arrival.Hours:00}:{StopTime.Arrival.Minutes:00}";
    public string SequenceText => StopTime.Sequence.ToString();
}

/// <summary>Display wrapper for a watch rule in lists.</summary>
public sealed class WatchCardViewModel
{
    public WatchCardViewModel(WatchRule watch, string? originName = null)
    {
        Watch = watch;
        Origin = string.IsNullOrWhiteSpace(originName) ? watch.OriginStopName : originName;
    }

    public WatchRule Watch { get; }
    public string Origin { get; }

    public string Name => string.IsNullOrWhiteSpace(Watch.Name)
        ? Loc.F("Commute_LineTitle", Watch.RouteShortName)
        : Watch.Name;

    public string LineTitle => Loc.F("Commute_LineTitle", Watch.RouteShortName);

    /// <summary>"Sapientia → Aleea Carpați".</summary>
    public string RouteTitle
    {
        get
        {
            var destination = Watch.Headsign?.Trim() ?? string.Empty;

            if (!string.IsNullOrEmpty(Origin) && !string.IsNullOrEmpty(destination))
            {
                return string.Equals(Origin, destination, StringComparison.OrdinalIgnoreCase)
                    ? destination
                    : $"{Origin} → {destination}";
            }

            return string.IsNullOrEmpty(destination) ? string.Empty : destination;
        }
    }

    public string Title => string.IsNullOrEmpty(RouteTitle)
        ? LineTitle
        : $"{LineTitle} : {RouteTitle}";

    public string ToggleButtonText => Watch.Enabled
        ? Loc.T("Watches_Disable")
        : Loc.T("Watches_Enable");

    public string DisplayName => Watch.Name;

    public bool HasCustomName
    {
        get
        {
            if (Watch.NameIsCustom)
            {
                return !string.IsNullOrWhiteSpace(Watch.Name);
            }

            if (string.IsNullOrWhiteSpace(Watch.Name))
            {
                return false;
            }

            var auto = $"Line {Watch.RouteShortName} → {Watch.Headsign}".Trim();
            var autoShort = $"Line {Watch.RouteShortName}";
            return !string.Equals(Watch.Name, auto, StringComparison.OrdinalIgnoreCase) &&
                   !string.Equals(Watch.Name, autoShort, StringComparison.OrdinalIgnoreCase);
        }
    }

    public string RouteLine => Title;

    public string BoardingLine => Loc.F("Watch_BoardAt", Watch.BoardingStopName);

    public string AlertLine => Watch.AlertStops.Count == 0
        ? Loc.T("Watch_NoWarnings")
        : Loc.F("Watch_WarnAt", string.Join(", ",
            Watch.AlertStops.OrderBy(a => a.StopSequence).Select(a => a.StopName)));

    public string WindowText
    {
        get
        {
            var times = Watch.DepartureMinutes.Count > 0
                ? Loc.F("Watch_Departures",
                    string.Join(", ", Watch.DepartureMinutes.Order().Select(FormatMinutes)))
                : $"{Watch.WindowStartMinutes / 60:00}:{Watch.WindowStartMinutes % 60:00}–" +
                  $"{Watch.WindowEndMinutes / 60:00}:{Watch.WindowEndMinutes % 60:00}";

            return $"{times} · {DescribeDays(Watch.Days)}";
        }
    }

    public bool Enabled => Watch.Enabled;

    private static string FormatMinutes(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    private static string DescribeDays(WeekdayFlags days)
    {
        if (days == WeekdayFlags.EveryDay)
        {
            return Loc.T("Common_EveryDay");
        }

        if (days == WeekdayFlags.None)
        {
            return Loc.T("Common_NoDays");
        }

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
}

/// <summary>Dashboard card combining a watch rule with the engine's live view.</summary>
public sealed class DashboardWatchCard
{
    public DashboardWatchCard(
        WatchRule watch,
        string? originName,
        WatchEvaluation? evaluation,
        bool serviceRunning,
        DateTimeOffset now,
        bool showTechnical)
    {
        Watch = watch;
        Evaluation = evaluation;

        var card = new WatchCardViewModel(watch, originName);
        LineTitle = card.LineTitle;
        RouteTitle = card.RouteTitle;
        DisplayName = card.DisplayName;
        HasCustomName = card.HasCustomName;
        WindowText = card.WindowText;
        NextDepartureText = DescribeNextDeparture(watch, now);

        var state = evaluation?.State ?? WatchEvaluationState.OutsideWindow;

        if (!serviceRunning)
        {
            // Watching is expected to be on via alarms; do not surface "off"
            // as a user-facing state (developer section shows it).
            StatusTitle = string.Empty;
            StatusDetail = NextDepartureText + ".";
            StatusColor = Color.FromArgb("#6B7280");
            return;
        }

        switch (state)
        {
            case WatchEvaluationState.OnTrip:
                StatusTitle = Loc.F(
                    "Watch_StopsAway",
                    evaluation!.VehicleId!,
                    Loc.Count(evaluation.StopsAway ?? 0, "Noun_StopAway_One", "Noun_StopAway_Many"));
                var match = showTechnical
                    ? " · " + Loc.T(evaluation.IsExactTrip ? "Watch_GtfsConfirmed" : "Watch_DirectionDetected")
                    : string.Empty;
                StatusDetail = Loc.F(
                    "Watch_MinTo", $"{evaluation.EtaMinutes:0}", watch.BoardingStopName) + match;
                StatusColor = Color.FromArgb("#16A34A");
                break;

            case WatchEvaluationState.Incoming:
                StatusTitle = Loc.F("Watch_Inbound", evaluation!.VehicleId!) +
                              (string.IsNullOrWhiteSpace(evaluation.Headsign)
                                  ? string.Empty
                                  : $" · {evaluation.Headsign}");
                var toNext = Loc.F(
                    "Watch_MinTo", $"{evaluation.EtaMinutes:0}", evaluation.NextStopName!);
                StatusDetail = string.Equals(
                    evaluation.NextStopName, watch.BoardingStopName, StringComparison.OrdinalIgnoreCase)
                    ? toNext
                    : Loc.F("Watch_Then", toNext, watch.BoardingStopName);
                StatusColor = Color.FromArgb("#2563EB");
                break;

            case WatchEvaluationState.WaitingForVehicle:
                StatusTitle = Loc.T("Watch_Waiting");
                StatusDetail = Loc.F("Watch_NoVehicle", NextDepartureText);
                StatusColor = Color.FromArgb("#D97706");
                break;

            default:
                StatusTitle = Loc.T("Watch_OutsideWindow");
                StatusDetail = NextDepartureText + ".";
                StatusColor = Color.FromArgb("#6B7280");
                break;
        }
    }

    public WatchRule Watch { get; }
    public WatchEvaluation? Evaluation { get; }

    public string LineTitle { get; }
    public string RouteTitle { get; }
    public string DisplayName { get; }
    public bool HasCustomName { get; }

    public string BoardingLine => Loc.F("Watch_BoardAt", Watch.BoardingStopName);

    public string AlertLine => Watch.AlertStops.Count == 0
        ? Loc.T("Watch_NoWarnings")
        : Loc.F("Watch_WarnAt", string.Join(", ",
            Watch.AlertStops.OrderBy(a => a.StopSequence).Select(a => a.StopName)));

    public string WindowText { get; }
    public string NextDepartureText { get; }
    public string StatusTitle { get; }
    public string StatusDetail { get; }
    public Color StatusColor { get; }

    public bool ShowStatusTitle => !string.IsNullOrWhiteSpace(StatusTitle);

    public string LastSeenText => Evaluation is null
        ? string.Empty
        : Loc.F("Watch_Updated", Evaluation.UpdatedAt.ToLocalTime().ToString("HH:mm:ss"));

    public bool ShowLastSeen => !string.IsNullOrWhiteSpace(LastSeenText);

    private static string DescribeNextDeparture(WatchRule watch, DateTimeOffset now)
    {
        if (watch.DepartureMinutes.Count == 0)
        {
            return Loc.T("Watch_NoDepartureSelected");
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

                if (candidate <= local)
                {
                    continue;
                }

                var time = $"{departure / 60:00}:{departure % 60:00}";
                return offset == 0
                    ? Loc.F("Watch_NextDeparture", time)
                    : Loc.F("Watch_NextDepartureDay", date.ToString("ddd", Loc.Culture), time);
            }
        }

        return Loc.T("Watch_NoUpcoming");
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
}

/// <summary>A departure chip with an explicit selected flag (avoids recycled
/// native selection visuals staying green).</summary>
public sealed partial class RouteDepartureItem : ObservableObject
{
    public RouteDepartureItem(int minutes, string label, string tripId)
    {
        Minutes = minutes;
        Label = label;
        TripId = tripId;
    }

    public int Minutes { get; }
    public string Label { get; }
    public string TripId { get; }

    [ObservableProperty]
    private bool _isSelected;

    public Color BackgroundColor => IsSelected
        ? (Application.Current?.RequestedTheme == AppTheme.Dark
            ? Color.FromArgb("#24301A")
            : Color.FromArgb("#EAF6D9"))
        : Colors.Transparent;

    public Color StrokeColor => IsSelected
        ? Color.FromArgb("#6FA82E")
        : (Application.Current?.RequestedTheme == AppTheme.Dark
            ? Color.FromArgb("#2A313B")
            : Color.FromArgb("#E3E7EC"));

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(BackgroundColor));
        OnPropertyChanged(nameof(StrokeColor));
    }
}

/// <summary>A commute suggestion with its own inline expansion state.</summary>
public sealed partial class CommuteOptionItem : LocalizedObservableObject
{
    public CommuteOptionItem(CommuteOption option)
    {
        Option = option;
    }

    public CommuteOption Option { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Chevron))]
    private bool _isExpanded;

    public string DirectionTitle => Option.DirectionTitle;
    public string TimingText => Option.TimingText;
    public string DestinationText => Option.DestinationText;
    public string WalkText => Option.WalkText;
    public string WalkDetailText => Option.WalkDetailText;
    public string ArrivalText => Option.ArrivalText;
    public string BoardingText => Loc.F("Commute_BoardAtDetail", Option.BoardingStop.Name);
    public string RideText => Option.RideText;
    public string Chevron => IsExpanded ? "▴" : "▾";

    protected override void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(DirectionTitle));
        OnPropertyChanged(nameof(TimingText));
        OnPropertyChanged(nameof(DestinationText));
        OnPropertyChanged(nameof(WalkText));
        OnPropertyChanged(nameof(WalkDetailText));
        OnPropertyChanged(nameof(ArrivalText));
        OnPropertyChanged(nameof(BoardingText));
        OnPropertyChanged(nameof(RideText));
    }
}

/// <summary>Live position summary for a route's vehicles.</summary>
public sealed class CurrentLocationItem : LocalizedObservableObject
{
    public CurrentLocationItem(string vehicleId, bool atStop, string stopName)
    {
        VehicleId = vehicleId;
        AtStop = atStop;
        StopName = stopName;
    }

    public string VehicleId { get; }
    public bool AtStop { get; }
    public string StopName { get; }

    public string BusText => Loc.F("Common_Bus", VehicleId);

    public string LocationText => AtStop
        ? Loc.F("Current_At", StopName)
        : Loc.F("Current_HeadingTo", StopName);

    protected override void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(BusText));
        OnPropertyChanged(nameof(LocationText));
    }
}

/// <summary>Display wrapper for a fired alert in history.</summary>
public sealed class AlertItemViewModel
{
    public AlertItemViewModel(AlertEvent alertEvent)
    {
        Event = alertEvent;
    }

    public AlertEvent Event { get; }

    public string Title => $"{Event.RouteShortName} · {Event.TriggerStopName}";
    public string Subtitle => Event.Message;
    public string TimeText => Event.FiredAt.ToLocalTime().ToString("MMM d, HH:mm", Loc.Culture);
    public string EtaText => Loc.F("Alerts_MinTo", $"{Event.EtaMinutes:0}", Event.BoardingStopName);
}
