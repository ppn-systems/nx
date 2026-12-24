// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.iOS;
using Foundation;
using Nx.iOS.Files;
using Nx.iOS.Push;
using Nx.iOS.Security;
using Nx.Shell;
using Nx.Shell.Platform;
using Nx.Shell.Platform.ContentProtection;
using Nx.Shell.Push;
using UIKit;
using UserNotifications;

namespace Nx.iOS;

/// <summary>
/// iOS application delegate hosting the Nx Avalonia application.
/// </summary>
[Register("AppDelegate")]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "UIKit application delegate naming convention; registered with the Objective-C runtime as AppDelegate.")]
public sealed class AppDelegate : AvaloniaAppDelegate<ShellApplication>
{
    /// <summary>APNs handed the app its device token.</summary>
    [Export("application:didRegisterForRemoteNotificationsWithDeviceToken:")]
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Objective-C selector callback must be an instance method.")]
    public void RegisteredForRemoteNotifications(UIApplication _, NSData deviceToken)
        => IosApnsTokenSource.Instance.OnRegistered(deviceToken);

    /// <summary>APNs registration failed (for example on a simulator or without the push entitlement).</summary>
    [Export("application:didFailToRegisterForRemoteNotificationsWithError:")]
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Objective-C selector callback must be an instance method.")]
    public void FailedToRegisterForRemoteNotifications(UIApplication _, NSError __)
        => IosApnsTokenSource.Instance.OnRegistrationFailed();

    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        // Runs while the app launches, before the shell starts: install the push token source (registration with
        // the server still happens only after sign-in) and ask the system for notification authorization.
        PushRegistrationHost.AppId = NSBundle.MainBundle.BundleIdentifier ?? string.Empty;
        PushRegistrationHost.TokenSource = IosApnsTokenSource.Instance;
        ContentProtectionHost.Service = IosContentProtectionService.Instance;
        PhoneFileHandoffHost.Handoff = new IosFileHandoff(() => this.Window?.RootViewController);
        // The session list names the device by its kind and system, never by UIDevice.Name, which can hold the owner's name.
        UIDevice device = UIDevice.CurrentDevice;
        PhoneDeviceNameHost.Name = PhoneDeviceName.ForIos(device.Model, device.SystemName, device.SystemVersion);
        // Set before the launch ends, or the tap that started the app is not delivered.
        UNUserNotificationCenter.Current.Delegate = PushTapDelegate.Instance;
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

                // A discarded registration comes back only when a signed-in account asks for a token.
                if (!IosApnsTokenSource.IsDiscarded)
                {
                    // UIKit requires remote-notification registration on the main thread.
                    NSRunLoop.Main.BeginInvokeOnMainThread(application.RegisterForRemoteNotifications);
                }
            });
}
