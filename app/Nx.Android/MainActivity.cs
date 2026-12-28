// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia.Android;
using Nx.Android.Platform;
using Nx.Android.Push;
using Nx.Android.Security;
using Nx.Shell;
using Nx.Shell.Platform;
using Nx.Shell.Platform.ContentProtection;

namespace Nx.Android;

/// <summary>
/// Main Android activity hosting the Nx Avalonia application. The window is resized for the keyboard, not panned:
/// before Android 11 the insets name a keyboard only then.
/// </summary>
[Activity(
    Label = "@string/app_name",
    Theme = "@style/Theme.AppCompat.Light.NoActionBar",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode
        | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const int NotificationPermissionRequestCode = 1001;

    private AndroidKeyboardWatcher? _keyboard;

    /// <summary>The activity that is in the foreground, or <see langword="null"/>.</summary>
    internal static MainActivity? Resumed { get; private set; }

    /// <inheritdoc />
    protected override void OnResume()
    {
        base.OnResume();
        Resumed = this;

        // The keyboard may have gone or changed while the app was away.
        _keyboard?.Measure();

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
        // The host re-applies the stored desired state, so an activity re-created while a protected room is open stays protected.
        ContentProtectionHost.Service = new AndroidContentProtectionService(this);

        KeyboardHost.IsReportedByHead = true;

        base.OnCreate(savedInstanceState);
        _keyboard = AndroidKeyboardWatcher.Start(this);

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
    protected override void OnDestroy()
    {
        _keyboard?.Stop();
        _keyboard = null;
        base.OnDestroy();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _keyboard?.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <inheritdoc />
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        PushTapIntent.Take(intent);
    }
}
