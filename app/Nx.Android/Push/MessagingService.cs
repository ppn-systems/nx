// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Firebase.Messaging;

namespace Nx.Android.Push;

/// <summary>
/// Receives FCM token rotation and data-only pushes. Message text never travels in the push: the notification only
/// shows the fixed localized text supplied by the server, and the app fetches content over Nalix after the tap.
/// </summary>
[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class MessagingService : FirebaseMessagingService
{
    /// <summary>Notification channel id; matches the channel the server targets.</summary>
    public const string ChannelId = "nx_messages";

    /// <summary>Creates the notification channel (idempotent). Safe to call before any notification is shown.</summary>
    public static void EnsureChannel(Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        NotificationManager? manager = context.GetSystemService(NotificationService) as NotificationManager;
        if (manager is null || manager.GetNotificationChannel(ChannelId) is not null)
        {
            return;
        }

        NotificationChannel channel = new(ChannelId, "Nx", NotificationImportance.High);
        manager.CreateNotificationChannel(channel);
    }

    /// <inheritdoc />
    public override void OnNewToken(string token)
    {
        base.OnNewToken(token);
        AndroidFcmTokenSource.NotifyTokenChanged(token);
    }

    /// <inheritdoc />
    public override void OnMessageReceived(RemoteMessage message)
    {
        base.OnMessageReceived(message);

        // Messages with a notification block are displayed by the system in the background; only data-only pushes
        // need a local notification, and only with the fixed text the server provided.
        if (message.GetNotification() is not null || message.Data is null)
        {
            return;
        }

        message.Data.TryGetValue("title", out string? title);
        message.Data.TryGetValue("body", out string? body);
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body))
        {
            return;
        }

        EnsureChannel(this);
        PendingIntent? open = PendingIntent.GetActivity(
            this,
            0,
            PackageManager?.GetLaunchIntentForPackage(PackageName ?? string.Empty),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        Notification notification = new NotificationCompat.Builder(this, ChannelId)
            .SetContentTitle(title ?? string.Empty)!
            .SetContentText(body ?? string.Empty)!
            .SetSmallIcon(ApplicationInfo?.Icon ?? 0)
            .SetAutoCancel(true)!
            .SetContentIntent(open)!
            .Build()!;

        (GetSystemService(NotificationService) as NotificationManager)?.Notify(Environment.TickCount & int.MaxValue, notification);
    }
}
