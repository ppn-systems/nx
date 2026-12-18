// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Avalonia;
using Avalonia.iOS;
using Foundation;
using Nx.iOS.Push;
using Nx.Shell;
using Nx.Shell.Push;
using UIKit;
using UserNotifications;

namespace Nx.iOS;

/// <summary>
/// iOS application delegate hosting the Nx Avalonia application.
/// </summary>
[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<ShellApplication>
{
    /// <summary>APNs handed the app its device token.</summary>
    [Export("application:didRegisterForRemoteNotificationsWithDeviceToken:")]
    public void RegisteredForRemoteNotifications(UIApplication application, NSData deviceToken)
        => IosApnsTokenSource.Instance.OnRegistered(deviceToken);

    /// <summary>APNs registration failed (for example on a simulator or without the push entitlement).</summary>
    [Export("application:didFailToRegisterForRemoteNotificationsWithError:")]
    public void FailedToRegisterForRemoteNotifications(UIApplication application, NSError error)
        => IosApnsTokenSource.Instance.OnRegistrationFailed();

    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        // Runs while the app launches, before the shell starts: install the push token source (registration with
        // the server still happens only after sign-in) and ask the system for notification authorization.
        PushRegistrationHost.AppId = NSBundle.MainBundle.BundleIdentifier ?? string.Empty;
        PushRegistrationHost.TokenSource = IosApnsTokenSource.Instance;
        RequestNotificationAuthorization(UIApplication.SharedApplication);

        return base.CustomizeAppBuilder(builder)
            .WithInterFont();
    }

    private static void RequestNotificationAuthorization(UIApplication application)
        => UNUserNotificationCenter.Current.RequestAuthorization(
            UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound | UNAuthorizationOptions.Badge,
            (granted, _) =>
            {
                if (!granted)
                {
                    IosApnsTokenSource.Instance.OnRegistrationFailed();
                    return;
                }

                // UIKit requires remote-notification registration on the main thread.
                NSRunLoop.Main.BeginInvokeOnMainThread(application.RegisterForRemoteNotifications);
            });
}
