// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Avalonia;
using Avalonia.iOS;
using Foundation;
using Nx.Shell;

namespace Nx.iOS;

/// <summary>
/// iOS application delegate hosting the Nx Avalonia application.
/// </summary>
[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<ShellApplication>
{
    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        => base.CustomizeAppBuilder(builder)
            .WithInterFont();
}
