using BusPing.Models;

namespace BusPing.Services.Interfaces;

public interface ICommuteService
{
    ActiveCommute? Active { get; }

    CommuteStatus? Status { get; }

    event EventHandler? Changed;

    /// <summary>Loads a persisted active commute after a restart.</summary>
    Task RestoreAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds direct A→B options for the candidate boarding stops. When a stop
    /// was picked manually the list contains just that stop.
    /// </summary>
    Task<IReadOnlyList<CommuteOption>> FindOptionsAsync(
        IReadOnlyList<StopDistance> boardingStops,
        Stop destination,
        CancellationToken cancellationToken = default);

    Task StartAsync(CommuteOption option, CancellationToken cancellationToken = default);

    Task ConfirmBoardingAsync(Guid commuteId, CancellationToken cancellationToken = default);

    Task CancelAsync(CancellationToken cancellationToken = default);

    /// <summary>Evaluates the active trip; called from the foreground service.</summary>
    Task TickAsync(CancellationToken cancellationToken = default);
}

public interface ICommuteNotifier
{
    Task ShowBusSoonAsync(ActiveCommute trip, double minutes, CancellationToken cancellationToken = default);

    /// <summary>Heads-up with an "I'm on board" action.</summary>
    Task ShowBoardingPromptAsync(ActiveCommute trip, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the always-on foreground notification while the user is waiting:
    /// walk to the stop and live bus ETA.
    /// </summary>
    Task UpdateWaitingAsync(
        ActiveCommute trip, double? minutes, CancellationToken cancellationToken = default);

    Task UpdateOnboardAsync(
        ActiveCommute trip, int stopsRemaining, double? minutes, CancellationToken cancellationToken = default);

    Task ShowDestinationSoonAsync(ActiveCommute trip, int stopsRemaining, CancellationToken cancellationToken = default);

    Task ShowArrivedAsync(ActiveCommute trip, CancellationToken cancellationToken = default);

    Task ClearAsync(CancellationToken cancellationToken = default);
}

public sealed record LocationPoint(double Latitude, double Longitude);

public interface ILocationProvider
{
    Task<LocationPoint?> GetCurrentAsync(CancellationToken cancellationToken = default);
}
