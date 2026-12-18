// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

#pragma warning disable IDE0005 // Using directive is unnecessary.

using System;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Avalonia;
using Avalonia.Android;
using Nx.Android.Push;
using Nx.Shell;
using Nx.Shell.Push;

namespace Nx.Android;

/// <summary>
/// Main Android activity hosting the Nx Avalonia application.
/// </summary>
[Activity(
    Label = "Nx",
    Theme = "@style/Theme.AppCompat.Light.NoActionBar",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity<ShellApplication>
{
    private const int NotificationPermissionRequestCode = 1001;

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Install the push token source before the shell starts; registration itself happens after sign-in.
        PushRegistrationHost.AppId = this.PackageName ?? "com.nx.chat";
        PushRegistrationHost.TokenSource = new AndroidFcmTokenSource(this);
        MessagingService.EnsureChannel(this);

        base.OnCreate(savedInstanceState);

        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && this.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            this.RequestPermissions([global::Android.Manifest.Permission.PostNotifications], NotificationPermissionRequestCode);
        }
    }

    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        => base.CustomizeAppBuilder(builder).WithInterFont();
}
