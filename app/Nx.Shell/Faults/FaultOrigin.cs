// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Shell.Faults;

/// <summary>Where an exception that reached the dispatcher came through, as far as its stack trace tells.</summary>
public enum FaultOrigin
{
    /// <summary>The stack trace names no dispatcher frame, so nothing can be told: stack traces may be stripped.</summary>
    Unknown,

    /// <summary>A dispatcher operation that did not pass through layout or rendering.</summary>
    Operation,

    /// <summary>Avalonia's layout or render pass, which does not recover from an exception.</summary>
    RenderPass,
}

/// <summary>Reads <see cref="FaultOrigin"/> from the frames of a stack trace.</summary>
/// <remarks>
/// Avalonia exposes nothing public that says a pass was interrupted, so the frame names are the sign. The headless tests
/// throw from real measure, arrange and render passes and fail when an Avalonia upgrade renames these.
/// </remarks>
public static class FaultOrigins
{
    private static readonly string[] s_passFrames =
    [
        "Avalonia.Layout.LayoutManager.",
        "Avalonia.Media.MediaContext.",
        "Avalonia.Rendering.",
    ];

    /// <summary>Returns the origin of <paramref name="exception"/>.</summary>
    public static FaultOrigin Of(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        string? trace = exception.StackTrace;
        if (trace is null)
        {
            return FaultOrigin.Unknown;
        }

        foreach (string frame in s_passFrames)
        {
            if (trace.Contains(frame, StringComparison.Ordinal))
            {
                return FaultOrigin.RenderPass;
            }
        }

        return trace.Contains("Avalonia.Threading.", StringComparison.Ordinal) ? FaultOrigin.Operation : FaultOrigin.Unknown;
    }
}
