using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using BusPing.Models;
using BusPing.Services.Interfaces;

// AndroidX fluent APIs are annotated as nullable; the builder is never null.
#pragma warning disable CS8602, CS8603

namespace BusPing.Services.Android;

public sealed class AndroidCommuteNotifier : ICommuteNotifier
{
    private const int BusSoonId = 2001;
    private const int BoardingPromptId = 2002;
    private const int DestinationSoonId = 2003;
    private const int ArrivedId = 2004;

    // Onboard notifications used a separate ongoing notification before v47;
    // keep cancelling the old id so upgrades do not leave a ghost behind.
    private const int LegacyOnboardId = 3000;

    /// <summary>
    /// The foreground-service notification doubles as the active-commute
    /// notification. While a trip is active its title/text show the commute
    /// instead of the generic "Watching your saved buses" line.
    /// </summary>
    private const int OngoingId = AndroidNotificationService.ServiceNotificationId;

    public Task ShowBusSoonAsync(
        ActiveCommute trip, double minutes, CancellationToken cancellationToken = default)
    {
        Show(
            BusSoonId,
            $"Line {trip.RouteShortName} in {Math.Max(0, minutes):0} min",
            $"Bus is approaching {trip.BoardingStopName}.",
            trip);
        return Task.CompletedTask;
    }

    public Task ShowBoardingPromptAsync(
        ActiveCommute trip, CancellationToken cancellationToken = default)
    {
        var context = global::Android.App.Application.Context;
        var confirm = new Intent(context, typeof(CommuteActionReceiver));
        confirm.SetAction(CommuteActionReceiver.ActionConfirmBoard);
        confirm.PutExtra(CommuteActionReceiver.ExtraCommuteId, trip.Id.ToString());

        var action = PendingIntent.GetBroadcast(
            context,
            BoardingPromptId,
            confirm,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var builder = new NotificationCompat.Builder(context, AndroidNotificationService.AlertChannelId)
            .SetSmallIcon(Resource.Drawable.ic_bus_notification)
            .SetContentTitle($"Line {trip.RouteShortName} is at {trip.BoardingStopName}")
            .SetContentText("Tap \"I'm on board\" to start the destination countdown.")
            .SetPriority(NotificationCompat.PriorityHigh)
            .SetAutoCancel(true)
            .SetContentIntent(OpenApp(context, trip))
            .AddAction(0, "I'm on board", action);

        NotificationManagerCompat.From(context).Notify(BoardingPromptId, builder.Build());
        return Task.CompletedTask;
    }

    public Task UpdateWaitingAsync(
        ActiveCommute trip, double? minutes, CancellationToken cancellationToken = default)
    {
        var bus = minutes is { } value
            ? $"Bus in {Math.Max(0, value):0} min"
            : "Locating bus…";

        var text = trip.BoardingWalkMeters switch
        {
            < 0 => bus,
            <= 5 => $"At the stop · {bus}",
            _ => $"~{WalkMinutes(trip.BoardingWalkMeters)} min walk " +
                 $"({trip.BoardingWalkMeters:0} m) · {bus}",
        };

        UpdateOngoing(trip, text);
        return Task.CompletedTask;
    }

    public Task UpdateOnboardAsync(
        ActiveCommute trip,
        int stopsRemaining,
        double? minutes,
        CancellationToken cancellationToken = default)
    {
        var stops = Math.Max(0, stopsRemaining);
        var eta = minutes is { } value ? $" · {Math.Max(0, value):0} min" : string.Empty;
        UpdateOngoing(trip, $"{stops} stop{(stops == 1 ? string.Empty : "s")} remaining{eta}");
        return Task.CompletedTask;
    }

    public Task ShowDestinationSoonAsync(
        ActiveCommute trip, int stopsRemaining, CancellationToken cancellationToken = default)
    {
        Show(
            DestinationSoonId,
            $"{Math.Max(1, stopsRemaining)} stops to {trip.DestinationStopName}",
            "Get ready to get off.",
            trip);
        return Task.CompletedTask;
    }

    public Task ShowArrivedAsync(ActiveCommute trip, CancellationToken cancellationToken = default)
    {
        Show(
            ArrivedId,
            $"You've arrived at {trip.DestinationStopName}",
            $"Line {trip.RouteShortName} reached your stop.",
            trip);
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        var context = global::Android.App.Application.Context;
        var manager = NotificationManagerCompat.From(context);
        manager.Cancel(BusSoonId);
        manager.Cancel(BoardingPromptId);
        manager.Cancel(DestinationSoonId);
        manager.Cancel(LegacyOnboardId);

        // Hand the ongoing notification back to the foreground service. If the
        // service is no longer running there is nothing to keep showing.
        if (BusWatchForegroundService.IsRunning)
        {
            var generic = AndroidNotificationService.BuildServiceNotification(
                context, "Watching your saved buses");
            manager.Notify(AndroidNotificationService.ServiceNotificationId, generic);
        }
        else
        {
            manager.Cancel(AndroidNotificationService.ServiceNotificationId);
        }

        return Task.CompletedTask;
    }

    private static void UpdateOngoing(ActiveCommute trip, string text)
    {
        var context = global::Android.App.Application.Context;

        var builder = new NotificationCompat.Builder(context, AndroidNotificationService.ServiceChannelId)
            .SetSmallIcon(Resource.Drawable.ic_bus_notification)
            .SetContentTitle($"Line {trip.RouteShortName} → {trip.DestinationStopName}")
            .SetContentText(text)
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(text))
            .SetOngoing(true)
            .SetOnlyAlertOnce(true)
            .SetSilent(true)
            .SetPriority(NotificationCompat.PriorityLow)
            .SetContentIntent(OpenApp(context, trip));

        NotificationManagerCompat.From(context).Notify(OngoingId, builder.Build());
    }

    private static void Show(int id, string title, string text, ActiveCommute trip)
    {
        var context = global::Android.App.Application.Context;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu &&
            ContextCompat.CheckSelfPermission(context, "android.permission.POST_NOTIFICATIONS")
                != Permission.Granted)
        {
            return;
        }

        var builder = new NotificationCompat.Builder(context, AndroidNotificationService.AlertChannelId)
            .SetSmallIcon(Resource.Drawable.ic_bus_notification)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(text))
            .SetPriority(NotificationCompat.PriorityHigh)
            .SetAutoCancel(true)
            .SetContentIntent(OpenApp(context, trip));

        NotificationManagerCompat.From(context).Notify(id, builder.Build());
    }

    private static int WalkMinutes(double meters) =>
        meters < 0 ? 0 : (int)Math.Ceiling(meters / 66.7); // 4 km/h

    private static PendingIntent OpenApp(Context context, ActiveCommute trip)
    {
        var intent = new Intent(context, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        intent.PutExtra("commuteId", trip.Id.ToString());

        return PendingIntent.GetActivity(
            context, trip.Id.GetHashCode(), intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
    }
}

[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class CommuteActionReceiver : BroadcastReceiver
{
    public const string ActionConfirmBoard = "ro.busping.commute.CONFIRM_BOARD";
    public const string ExtraCommuteId = "commuteId";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.Action != ActionConfirmBoard ||
            !Guid.TryParse(intent.GetStringExtra(ExtraCommuteId), out var commuteId))
        {
            return;
        }

        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<ICommuteService>() is { } commute)
        {
            _ = commute.ConfirmBoardingAsync(commuteId);
        }
    }
}
