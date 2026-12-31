// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Nx.UI.Core.Text.MessageText;

namespace Nx.UI.Components.Services;

/// <summary>
/// Cross-platform external link launcher using Avalonia's <see cref="Avalonia.Platform.Storage.ILauncher"/>.
/// </summary>
public static class ExternalUriLauncher
{
    /// <summary>Optional test hook intercepting launched URIs in headless UI tests.</summary>
    public static Func<Uri, Task<bool>>? LaunchOverride { get; set; }

    /// <summary>Opens a validated external <paramref name="uri"/> using the platform browser or mail client.</summary>
    public static async Task<bool> LaunchAsync(Visual? sourceVisual, Uri? uri)
    {
        if (uri is null || !ExternalLinkValidator.TryNormalizeExternalUri(uri.OriginalString, out Uri? safeUri) || safeUri is null)
        {
            return false;
        }

        if (LaunchOverride is not null)
        {
            return await LaunchOverride(safeUri).ConfigureAwait(true);
        }

        TopLevel? topLevel = sourceVisual is null ? null : TopLevel.GetTopLevel(sourceVisual);
        if (topLevel?.Launcher is null)
        {
            return false;
        }

        return await topLevel.Launcher.LaunchUriAsync(safeUri).ConfigureAwait(true);
    }

    /// <summary>Normalizes and launches <paramref name="rawText"/> if it represents a safe <c>http</c>, <c>https</c>, or <c>mailto</c> link.</summary>
    public static Task<bool> TryLaunchRawAsync(Visual? sourceVisual, string? rawText)
        => ExternalLinkValidator.TryNormalizeExternalUri(rawText, out Uri? uri) && uri is not null
            ? LaunchAsync(sourceVisual, uri)
            : Task.FromResult(false);
}
