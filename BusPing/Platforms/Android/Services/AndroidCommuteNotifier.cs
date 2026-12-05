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
    public const string ActiveChannelId = "commute_active";

    private const int BusSoonId = 2001;
    private const int BoardingPromptId = 2002;
    private const int DestinationSoonId = 2003;
    private const int ArrivedId = 2004;
    private const int OnboardId = 3000;

    public static void EnsureChannel()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
        {
            return;
        }

        var context = global::Android.App.Application.Context;
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        if (manager is null)
        {
            return;
        }

        var channel = new NotificationChannel(
            ActiveChannelId, "Active commute", NotificationImportance.Low)
        {
            Description = "Stops remaining during an active commute",
        };
        channel.SetShowBadge(false);
        manager.CreateNotificationChannel(channel);
    }

    public Task ShowBusSoonAsync(
        ActiveCommute trip, double minutes, CancellationToken cancellationToken = default)
    {
        Show(
            BusSoonId,
            $"Line {trip.RouteShortName} in {Math.Max(0, minutes):0} min",
            $"Bus is approaching {trip.BoardingStopName}.",
            highPriority: true,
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

    public Task UpdateOnboardAsync(
        ActiveCommute trip,
        int stopsRemaining,
        double? minutes,
        CancellationToken cancellationToken = default)
    {
        EnsureChannel();

        var context = global::Android.App.Application.Context;
        var stops = Math.Max(0, stopsRemaining);
        var eta = minutes is { } value ? $" · {Math.Max(0, value):0} min" : string.Empty;

        var builder = new NotificationCompat.Builder(context, ActiveChannelId)
            .SetSmallIcon(Resource.Drawable.ic_bus_notification)
            .SetContentTitle($"Line {trip.RouteShortName} to {trip.DestinationStopName}")
            .SetContentText($"{stops} stop{(stops == 1 ? string.Empty : "s")} remaining{eta}")
            .SetOngoing(true)
            .SetOnlyAlertOnce(true)
            .SetSilent(true)
            .SetPriority(NotificationCompat.PriorityLow)
            .SetContentIntent(OpenApp(context, trip));

        NotificationManagerCompat.From(context).Notify(OnboardId, builder.Build());
        return Task.CompletedTask;
    }

    public Task ShowDestinationSoonAsync(
        ActiveCommute trip, int stopsRemaining, CancellationToken cancellationToken = default)
    {
        Show(
            DestinationSoonId,
            $"{Math.Max(1, stopsRemaining)} stops to {trip.DestinationStopName}",
            "Get ready to get off.",
            highPriority: true,
            trip);
        return Task.CompletedTask;
    }

    public Task ShowArrivedAsync(ActiveCommute trip, CancellationToken cancellationToken = default)
    {
        Show(
            ArrivedId,
            $"You've arrived at {trip.DestinationStopName}",
            $"Line {trip.RouteShortName} reached your stop.",
            highPriority: true,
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
        manager.Cancel(OnboardId);
        manager.Cancel(ArrivedId);
        return Task.CompletedTask;
    }

    private static void Show(
        int id, string title, string text, bool highPriority, ActiveCommute trip)
    {
        var context = global::Android.App.Application.Context;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu &&
            ContextCompat.CheckSelfPermission(context, "android.permission.POST_NOTIFICATIONS")
                != Permission.Granted)
        {
            return;
        }

        var channel = highPriority
            ? AndroidNotificationService.AlertChannelId
            : ActiveChannelId;

        var builder = new NotificationCompat.Builder(context, channel)
            .SetSmallIcon(Resource.Drawable.ic_bus_notification)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetPriority(highPriority ? NotificationCompat.PriorityHigh : NotificationCompat.PriorityLow)
            .SetAutoCancel(true)
            .SetContentIntent(OpenApp(context, trip));

        NotificationManagerCompat.From(context).Notify(id, builder.Build());
    }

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
