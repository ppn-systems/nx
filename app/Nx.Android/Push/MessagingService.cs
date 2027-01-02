// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Firebase.Messaging;
using Nx.Releases.Branding;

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

        using NotificationChannel channel = new(ChannelId, ClientBrand.DisplayName, NotificationImportance.High);
        manager.CreateNotificationChannel(channel);
    }

    /// <inheritdoc />
    public override void OnCreate()
    {
        base.OnCreate();
        AndroidFcmTokenSource.ResumePendingDiscard(this);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Binding 126.0.2 marks <c>OnNewToken</c> obsolete with no successor that delivers the rotated registration token
    /// (<c>OnRegistered</c> only yields an installation id), so it is still the only way to learn a rotated token.
    /// </remarks>
#pragma warning disable CS0672
    public override void OnNewToken(string token)
#pragma warning restore CS0672
    {
        ArgumentNullException.ThrowIfNull(token);
#pragma warning disable CS0618
        base.OnNewToken(token);
#pragma warning restore CS0618
        AndroidFcmTokenSource.NotifyTokenChanged(token);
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
        // Cleared to and kept single, so that a running activity is handed this intent instead of only coming forward.
        using Intent tap = new(this, typeof(MainActivity));
        _ = tap.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        foreach (KeyValuePair<string, string> pair in message.Data)
        {
            _ = tap.PutExtra(pair.Key, pair.Value);
        }

        using PendingIntent? open = PendingIntent.GetActivity(
            this,
            RequestCode(message.Data),
            tap,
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

    // One per organization and room, conversation or customer, the same in every process: notifications must not overwrite each other's target.
    private static int RequestCode(IDictionary<string, string> data)
    {
        _ = data.TryGetValue("organization", out string? organization);
        _ = data.TryGetValue("room", out string? room);
        _ = data.TryGetValue("conversation", out string? conversation);
        _ = data.TryGetValue("contact", out string? contact);

        int code = 0;
        foreach (char c in $"{organization}/{room}{conversation}{contact}")
        {
            code = unchecked((31 * code) + c);
        }

        return code;
    }
}
