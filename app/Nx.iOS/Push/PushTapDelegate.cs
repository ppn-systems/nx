// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Foundation;
using Nx.Shell.Push;
using UserNotifications;

namespace Nx.iOS.Push;

/// <summary>
/// Hands the data of a tapped notification to the shell. There is no <c>willPresent</c> on purpose: a push that arrives
/// while the app is in the foreground shows nothing.
/// </summary>
internal sealed class PushTapDelegate : UNUserNotificationCenterDelegate
{
    /// <summary>The system keeps no strong reference to its delegate, so this one is held here.</summary>
    public static PushTapDelegate Instance { get; } = new();

    /// <inheritdoc />
    public override void DidReceiveNotificationResponse(UNUserNotificationCenter center, UNNotificationResponse response, Action completionHandler)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(completionHandler);

        try
        {
            if (!response.IsDefaultAction)
            {
                return;
            }

            // The values are never logged.
            Dictionary<string, string> values = new(StringComparer.Ordinal);
            foreach (KeyValuePair<NSObject, NSObject> pair in response.Notification.Request.Content.UserInfo)
            {
                if (pair.Key is NSString key && pair.Value is NSString value)
                {
                    values[key.ToString()] = value.ToString();
                }
            }

            PushTapRelay.Shared.Submit(values);
        }
        finally
        {
            completionHandler();
        }
    }
}
