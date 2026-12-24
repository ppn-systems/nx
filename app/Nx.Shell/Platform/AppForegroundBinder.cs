// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace Nx.Shell.Platform;

/// <summary>
/// Reports whether the app is in front. The desktop follows its main window; a phone follows the app going to the
/// background and coming back.
/// </summary>
internal static class AppForegroundBinder
{
    /// <summary>Reports when <paramref name="window"/> has opened and whenever it is hidden, minimised or (de)activated.</summary>
    public static void BindWindow(Window window, Action<bool> report)
    {
        window.Opened += (_, _) => report(IsInFront(window.IsVisible, window.WindowState, window.IsActive));
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty
                || e.Property == Window.WindowStateProperty
                || e.Property == WindowBase.IsActiveProperty)
            {
                report(IsInFront(window.IsVisible, window.WindowState, window.IsActive));
            }
        };
    }

    /// <summary>Reports the app of a phone going to the background and coming back.</summary>
    public static void BindLifetime(IActivatableLifetime lifetime, Action<bool> report)
    {
        lifetime.Activated += (_, e) => ReportBackground(e, inFront: true, report);
        lifetime.Deactivated += (_, e) => ReportBackground(e, inFront: false, report);
    }

    // An inactive window may be covered, which the app cannot tell: only an active one counts.
    internal static bool IsInFront(bool isVisible, WindowState state, bool isActive)
        => isVisible && state != WindowState.Minimized && isActive;

    // The other kinds (a link, a file, a reopen) say nothing about the background.
    internal static void ReportBackground(ActivatedEventArgs e, bool inFront, Action<bool> report)
    {
        if (e.Kind == ActivationKind.Background)
        {
            report(inFront);
        }
    }
}
