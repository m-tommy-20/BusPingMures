using BusPing.Models;
using BusPing.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Maui.Graphics;

namespace BusPing.ViewModels;

public abstract partial class BaseViewModel : ObservableObject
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
public sealed class RouteItemViewModel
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
        ? $"{TripCount} trips"
        : Route.LongName;

    public string Detail => $"{TripCount} scheduled trips · {StopCount} stops";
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
        ? $"Line {Watch.RouteShortName}"
        : Watch.Name;

    public string LineTitle => $"Line {Watch.RouteShortName}";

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

    public string ToggleButtonText => Watch.Enabled ? "Disable" : "Enable";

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

    public string BoardingLine => $"Board at {Watch.BoardingStopName}";

    public string AlertLine => Watch.AlertStops.Count == 0
        ? "No warning stops selected"
        : "Warn at " + string.Join(", ", Watch.AlertStops.OrderBy(a => a.StopSequence).Select(a => a.StopName));

    public string WindowText
    {
        get
        {
            var times = Watch.DepartureMinutes.Count > 0
                ? "Departures " + string.Join(", ", Watch.DepartureMinutes.Order().Select(FormatMinutes))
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
            return "every day";
        }

        if (days == WeekdayFlags.None)
        {
            return "no days selected";
        }

        var names = new List<string>(7);
        if (days.HasFlag(WeekdayFlags.Monday)) names.Add("Mon");
        if (days.HasFlag(WeekdayFlags.Tuesday)) names.Add("Tue");
        if (days.HasFlag(WeekdayFlags.Wednesday)) names.Add("Wed");
        if (days.HasFlag(WeekdayFlags.Thursday)) names.Add("Thu");
        if (days.HasFlag(WeekdayFlags.Friday)) names.Add("Fri");
        if (days.HasFlag(WeekdayFlags.Saturday)) names.Add("Sat");
        if (days.HasFlag(WeekdayFlags.Sunday)) names.Add("Sun");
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
                StatusTitle = $"{evaluation!.VehicleId} · {evaluation.StopsAway} stop(s) away";
                var match = showTechnical
                    ? (evaluation.IsExactTrip ? " · GTFS-confirmed" : " · direction detected")
                    : string.Empty;
                StatusDetail = $"{evaluation.EtaMinutes:0} min to {watch.BoardingStopName}{match}";
                StatusColor = Color.FromArgb("#16A34A");
                break;

            case WatchEvaluationState.Incoming:
                StatusTitle = $"{evaluation!.VehicleId} inbound" +
                              (string.IsNullOrWhiteSpace(evaluation.Headsign)
                                  ? string.Empty
                                  : $" · {evaluation.Headsign}");
                StatusDetail = $"{evaluation.EtaMinutes:0} min to {evaluation.NextStopName}" +
                               (string.Equals(evaluation.NextStopName, watch.BoardingStopName,
                                   StringComparison.OrdinalIgnoreCase)
                                   ? string.Empty
                                   : $", then {watch.BoardingStopName}");
                StatusColor = Color.FromArgb("#2563EB");
                break;

            case WatchEvaluationState.WaitingForVehicle:
                StatusTitle = "Waiting for a bus";
                StatusDetail = "No matching vehicle in the live feed yet. " + NextDepartureText + ".";
                StatusColor = Color.FromArgb("#D97706");
                break;

            default:
                StatusTitle = "Outside the watch window";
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

    public string BoardingLine => $"Board at {Watch.BoardingStopName}";

    public string AlertLine => Watch.AlertStops.Count == 0
        ? "No warning stops selected"
        : "Warn at " + string.Join(", ",
            Watch.AlertStops.OrderBy(a => a.StopSequence).Select(a => a.StopName));

    public string WindowText { get; }
    public string NextDepartureText { get; }
    public string StatusTitle { get; }
    public string StatusDetail { get; }
    public Color StatusColor { get; }

    public bool ShowStatusTitle => !string.IsNullOrWhiteSpace(StatusTitle);

    public string LastSeenText => Evaluation is null
        ? string.Empty
        : $"updated {Evaluation.UpdatedAt.ToLocalTime():HH:mm:ss}";

    public bool ShowLastSeen => !string.IsNullOrWhiteSpace(LastSeenText);

    private static string DescribeNextDeparture(WatchRule watch, DateTimeOffset now)
    {
        if (watch.DepartureMinutes.Count == 0)
        {
            return "No departure selected";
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

                var prefix = offset == 0 ? "Next departure" : $"Next departure {date:ddd}";
                return $"{prefix} {departure / 60:00}:{departure % 60:00}";
            }
        }

        return "No upcoming departure";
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
public sealed partial class CommuteOptionItem : ObservableObject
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
    public string BoardingText => $"Board at {Option.BoardingStop.Name}";
    public string RideText => $"{Option.RideMinutes} min ride";
    public string Chevron => IsExpanded ? "▴" : "▾";
}

/// <summary>Live position summary for a route's vehicles.</summary>
public sealed class CurrentLocationItem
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

    public string BusText => $"Bus {VehicleId}";

    public string LocationText => AtStop ? $"At {StopName}" : $"Heading to {StopName}";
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
    public string TimeText => Event.FiredAt.ToLocalTime().ToString("MMM d, HH:mm");
    public string EtaText => $"{Event.EtaMinutes:0} min to {Event.BoardingStopName}";
}
