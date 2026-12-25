// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;

namespace Nx.Desktop;

/// <summary>The Windows platform options, with the way of drawing that support can ask for at start.</summary>
internal static class DrawingOptions
{
    private const string ArgumentPrefix = "--drawing=";

    /// <summary>
    /// Builds the options from the start arguments. Anything but exactly one known <c>--drawing=</c> value on
    /// Windows keeps Avalonia's defaults, so that an argument never stops a start.
    /// </summary>
    public static Win32PlatformOptions Create(string[] args, bool isWindows)
    {
        Win32PlatformOptions options = new() { OverlayPopups = true };
        string[] drawing = Array.FindAll(args, static a => a.StartsWith(ArgumentPrefix, StringComparison.OrdinalIgnoreCase));
        if (!isWindows || drawing.Length != 1)
        {
            return options;
        }

        string value = drawing[0][ArgumentPrefix.Length..];
        if (value.Equals("redirection", StringComparison.OrdinalIgnoreCase))
        {
            options.CompositionMode = [Win32CompositionMode.RedirectionSurface];
        }
        else if (value.Equals("software", StringComparison.OrdinalIgnoreCase))
        {
            options.RenderingMode = [Win32RenderingMode.Software];
            options.CompositionMode = [Win32CompositionMode.RedirectionSurface];
        }

        return options;
    }
}
