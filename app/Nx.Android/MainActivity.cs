// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Avalonia.Android;
using Nx.Android.Push;
using Nx.Android.Security;
using Nx.Shell;
using Nx.Shell.Platform.ContentProtection;
using Nx.Shell.Push;

namespace Nx.Android;

/// <summary>
/// Main Android activity hosting the Nx Avalonia application.
/// </summary>
[Activity(
    Label = "Nx",
    Theme = "@style/Theme.AppCompat.Light.NoActionBar",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const int NotificationPermissionRequestCode = 1001;

    /// <summary>The activity that is in the foreground, or <see langword="null"/>.</summary>
    internal static MainActivity? Resumed { get; private set; }

    /// <inheritdoc />
    protected override void OnResume()
    {
        base.OnResume();
        Resumed = this;

        // An activity that is created again gets no "activated" from Avalonia for its first start.
        (Avalonia.Application.Current as ShellApplication)?.SetAppInFront(true);
    }

    /// <inheritdoc />
    protected override void OnPause()
    {
        if (ReferenceEquals(Resumed, this))
        {
            Resumed = null;
        }

        base.OnPause();
    }

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Install the push token source before the shell starts; registration itself happens after sign-in.
        PushRegistrationHost.AppId = this.PackageName ?? "com.nx.chat";
        PushRegistrationHost.TokenSource = new AndroidFcmTokenSource(this);
        MessagingService.EnsureChannel(this);

        // The host re-applies the stored desired state, so an activity re-created while a protected room is open stays protected.
        ContentProtectionHost.Service = new AndroidContentProtectionService(this);

        base.OnCreate(savedInstanceState);

        // An activity that is created again still has the intent of a tap it already followed.
        if (savedInstanceState is null)
        {
            PushTapIntent.Take(this.Intent);
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && this.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            this.RequestPermissions([global::Android.Manifest.Permission.PostNotifications], NotificationPermissionRequestCode);
        }
    }

    /// <inheritdoc />
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        PushTapIntent.Take(intent);
    }
}
