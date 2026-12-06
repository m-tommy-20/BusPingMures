using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using BusPing.Localization;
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
            Loc.F("Notify_LineIn", trip.RouteShortName, $"{Math.Max(0, minutes):0}"),
            Loc.F("Notify_Approaching", trip.BoardingStopName),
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
            .SetContentTitle(Loc.F("Notify_AtStop", trip.RouteShortName, trip.BoardingStopName))
            .SetContentText(Loc.T("Notify_BoardingPrompt"))
            .SetPriority(NotificationCompat.PriorityHigh)
            .SetAutoCancel(true)
            .SetContentIntent(OpenApp(context, trip))
            .AddAction(0, Loc.T("Commute_OnBoard"), action);

        NotificationManagerCompat.From(context).Notify(BoardingPromptId, builder.Build());
        return Task.CompletedTask;
    }

    public Task UpdateWaitingAsync(
        ActiveCommute trip, double? minutes, CancellationToken cancellationToken = default)
    {
        var bus = minutes is { } value
            ? Loc.F("Notify_BusOnly", $"{Math.Max(0, value):0}")
            : Loc.T("Notify_Locating");

        var walkMinutes = WalkMinutes(trip.BoardingWalkMeters);
        var meters = $"{trip.BoardingWalkMeters:0}";

        var text = trip.BoardingWalkMeters switch
        {
            < 0 => bus,
            <= 5 => minutes is { } atStop
                ? Loc.F("Notify_AtStopText", $"{Math.Max(0, atStop):0}")
                : $"{Loc.T("Commute_AtBoarding")} · {bus}",
            _ => minutes is { } eta
                ? Loc.F("Notify_WaitingText", walkMinutes, meters, $"{Math.Max(0, eta):0}")
                : $"{Loc.F("Commute_WalkToStop", walkMinutes, meters)} · {bus}",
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
        var stopText = Loc.Count(stops, "Noun_StopRemaining_One", "Noun_StopRemaining_Many");
        var text = minutes is { } value
            ? Loc.F("Notify_OnboardText", stopText, $"{Math.Max(0, value):0}")
            : Loc.F("Notify_OnboardTextNoEta", stopText);
        UpdateOngoing(trip, text);
        return Task.CompletedTask;
    }

    public Task ShowDestinationSoonAsync(
        ActiveCommute trip, int stopsRemaining, CancellationToken cancellationToken = default)
    {
        Show(
            DestinationSoonId,
            Loc.F(
                "Notify_DestinationSoonTitle",
                Loc.Count(Math.Max(1, stopsRemaining), "Noun_Stop_One", "Noun_Stop_Many"),
                trip.DestinationStopName),
            Loc.T("Notify_GetReady"),
            trip);
        return Task.CompletedTask;
    }

    public Task ShowArrivedAsync(ActiveCommute trip, CancellationToken cancellationToken = default)
    {
        Show(
            ArrivedId,
            Loc.F("Notify_ArrivedTitle", trip.DestinationStopName),
            Loc.F("Notify_ArrivedText", trip.RouteShortName),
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
                context, Loc.T("Notify_ServiceText"));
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
            .SetContentTitle(Loc.F("Notify_OnboardTitle", trip.RouteShortName, trip.DestinationStopName))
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
