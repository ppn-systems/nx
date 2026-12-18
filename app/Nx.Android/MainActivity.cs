// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

#pragma warning disable IDE0005 // Using directive is unnecessary.

using Android.App;
using Android.Content.PM;
using Avalonia;
using Avalonia.Android;
using Nx.Shell;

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
    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        => base.CustomizeAppBuilder(builder).WithInterFont();
}
