// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Nx.Shell;

namespace Nx.Android;

/// <summary>
/// Android application class that boots the Avalonia <see cref="ShellApplication"/>.
/// </summary>
[Application]
public sealed class AndroidApplication : AvaloniaAndroidApplication<ShellApplication>
{
    /// <summary>Initializes a new <see cref="AndroidApplication"/>; invoked by the Android runtime.</summary>
    public AndroidApplication(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        => base.CustomizeAppBuilder(builder).WithInterFont();
}
