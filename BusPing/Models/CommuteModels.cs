namespace BusPing.Models;

public enum CommuteState
{
    Waiting = 0,
    Onboard = 1,
}

/// <summary>
/// A trip the user has started: one boarding stop, one destination stop and the
/// GTFS trip instance being followed.
/// </summary>
public sealed class ActiveCommute
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public CommuteState State { get; set; } = CommuteState.Waiting;

    public string RouteId { get; set; } = string.Empty;
    public string RouteShortName { get; set; } = string.Empty;
    public string DirectionId { get; set; } = string.Empty;
    public string Headsign { get; set; } = string.Empty;

    public string TripId { get; set; } = string.Empty;
    public DateOnly ServiceDate { get; set; }

    public string BoardingStopId { get; set; } = string.Empty;
    public string BoardingStopName { get; set; } = string.Empty;
    public int BoardingSequence { get; set; }
    public double BoardingLatitude { get; set; }
    public double BoardingLongitude { get; set; }
    public double BoardingWalkMeters { get; set; }

    public string DestinationStopId { get; set; } = string.Empty;
    public string DestinationStopName { get; set; } = string.Empty;
    public int DestinationSequence { get; set; }
    public double DestinationLatitude { get; set; }
    public double DestinationLongitude { get; set; }

    public string? VehicleId { get; set; }
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;

    public bool BusSoonNotified { get; set; }
    public bool BoardingPromptNotified { get; set; }
    public bool DestinationSoonNotified { get; set; }
    public bool ArrivalNotified { get; set; }
}

/// <summary>A boarding stop candidate and how far it is from the origin point.</summary>
public sealed record StopDistance(Stop Stop, double Meters);

/// <summary>A direct A→B option produced by the commute planner.</summary>
public sealed record CommuteOption(
    string RouteId,
    string RouteShortName,
    string DirectionId,
    string Headsign,
    string TripId,
    DateOnly ServiceDate,
    Stop BoardingStop,
    int BoardingSequence,
    Stop DestinationStop,
    int DestinationSequence,
    int BoardingDepartureSeconds,
    int DestinationArrivalSeconds,
    double WalkMeters,
    double? LiveEtaMinutes,
    string? VehicleId,
    bool IsLive,
    DateTimeOffset ArrivalAt)
{
    /// <summary>Walking time at 4 km/h; 0 when the distance is unknown.</summary>
    public int WalkMinutes => WalkMeters < 0
        ? 0
        : (int)Math.Ceiling(WalkMeters / 66.7);

    public int RideMinutes =>
        Math.Max(1, (int)Math.Round((DestinationArrivalSeconds - BoardingDepartureSeconds) / 60.0));

    public string LineTitle => $"Line {RouteShortName}";

    public string DirectionTitle => string.IsNullOrWhiteSpace(Headsign)
        ? $"Line {RouteShortName}"
        : $"Line {RouteShortName} → {Headsign}";

    public string WalkText => WalkMeters < 0
        ? "walk time unavailable"
        : WalkMeters <= 5
            ? "at the stop"
            : $"~{WalkMinutes} min walk";

    public string WalkDetailText => WalkMeters < 0
        ? "Walk time unavailable"
        : WalkMeters <= 5
            ? "You are at the stop"
            : $"~{WalkMinutes} min walk ({WalkMeters:0} m)";

    public string TimingText => IsLive
        ? $"Bus in {Math.Max(0, LiveEtaMinutes ?? 0):0} min · {RideMinutes} min ride"
        : $"Scheduled {BoardingDepartureSeconds / 3600:00}:{BoardingDepartureSeconds / 60 % 60:00} · {RideMinutes} min ride";

    public string ArrivalText => $"Arrive {ArrivalAt.ToLocalTime():HH:mm}";

    public string DestinationText => $"to {DestinationStop.Name}";
}

/// <summary>Live status of the active commute, rebuilt on every evaluation tick.</summary>
public sealed record CommuteStatus(
    ActiveCommute Trip,
    int? StopsRemaining,
    double? EtaMinutes,
    bool IsStale);
