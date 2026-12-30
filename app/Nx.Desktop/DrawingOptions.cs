// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;

namespace Nx.Desktop;

/// <summary>The Windows platform options: how the window is drawn, by Windows version and start argument.</summary>
internal static class DrawingOptions
{
    private const string ArgumentPrefix = "--drawing=";

    private const int FirstWindows11Build = 22000;

    /// <summary>
    /// Windows 10 shows the window through the redirection surface: with Avalonia's composition, the mouse lands
    /// below the pointer in a maximized window that is excluded from screen capture. It also draws in software: the
    /// UI thread waits for the render thread without a time limit, so a graphics driver call that never returns leaves
    /// a white window that cannot be closed, and Avalonia does not fall back to software after the start. Exactly one
    /// known <c>--drawing=</c> value replaces that choice; anything else is ignored, so that an argument never stops a
    /// start.
    /// </summary>
    /// <param name="args">The start arguments.</param>
    /// <param name="windowsBuild">The Windows build number, or null on another operating system.</param>
    public static Win32PlatformOptions Create(string[] args, int? windowsBuild)
    {
        Win32PlatformOptions options = new() { OverlayPopups = true };
        if (windowsBuild is null)
        {
            return options;
        }

        string[] drawing = Array.FindAll(args, static a => a.StartsWith(ArgumentPrefix, StringComparison.OrdinalIgnoreCase));
        string value = drawing.Length == 1 ? drawing[0][ArgumentPrefix.Length..] : string.Empty;
        if (value.Equals("composition", StringComparison.OrdinalIgnoreCase))
        {
            return options;
        }

        bool isRedirection = value.Equals("redirection", StringComparison.OrdinalIgnoreCase);
        bool isSoftware = value.Equals("software", StringComparison.OrdinalIgnoreCase)
            || (!isRedirection && windowsBuild < FirstWindows11Build);
        if (isSoftware)
        {
            options.RenderingMode = [Win32RenderingMode.Software];
        }

        if (isSoftware || isRedirection)
        {
            options.CompositionMode = [Win32CompositionMode.RedirectionSurface];
        }

        return options;
    }
}
