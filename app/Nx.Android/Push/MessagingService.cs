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
        ArgumentNullException.ThrowIfNull(context);

        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        if (context.GetSystemService(NotificationService) is not NotificationManager manager
            || manager.GetNotificationChannel(ChannelId) is not null)
        {
            return;
        }

        using NotificationChannel channel = new(ChannelId, "Nx", NotificationImportance.High);
        manager.CreateNotificationChannel(channel);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>OnNewToken</c> is obsolete in Firebase Messaging 26; <c>OnRegistered</c> fires on (re)registration, after
    /// which the current token is fetched with <c>Register()</c>. The token is never logged.
    /// </remarks>
    public override void OnRegistered(string installationId)
    {
        base.OnRegistered(installationId);
        _ = AndroidFcmTokenSource.NotifyRegisteredAsync();
    }

    /// <inheritdoc />
    public override void OnMessageReceived(RemoteMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        base.OnMessageReceived(message);

        // Messages with a notification block are displayed by the system in the background; only data-only pushes
        // need a local notification, and only with the fixed text the server provided.
        if (message.GetNotification() is not null || message.Data is null)
        {
            return;
        }

        _ = message.Data.TryGetValue("title", out string? title);
        _ = message.Data.TryGetValue("body", out string? body);
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body))
        {
            return;
        }

        EnsureChannel(this);
        using PendingIntent? open = PendingIntent.GetActivity(
            this,
            0,
            this.PackageManager?.GetLaunchIntentForPackage(this.PackageName ?? string.Empty),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        using NotificationCompat.Builder builder = new(this, ChannelId);
        _ = builder.SetContentTitle(title ?? string.Empty);
        _ = builder.SetContentText(body ?? string.Empty);
        _ = builder.SetSmallIcon(Resource.Drawable.ic_stat_nx); // 0 is an invalid small icon; use the dedicated monochrome status icon.
        _ = builder.SetAutoCancel(true);
        _ = builder.SetContentIntent(open);

        using Notification? notification = builder.Build();
        if (notification is not null)
        {
            (this.GetSystemService(NotificationService) as NotificationManager)?.Notify(Environment.TickCount & int.MaxValue, notification);
        }
    }
}
