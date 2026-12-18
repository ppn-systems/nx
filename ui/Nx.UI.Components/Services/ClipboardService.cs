// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Components.Services;

/// <summary>
/// <see cref="IClipboardService"/> backed by the host <see cref="TopLevel.Clipboard"/>.
/// </summary>
public sealed class ClipboardService : IClipboardService
{
    private readonly Visual _root;

    /// <summary>Initializes a new <see cref="ClipboardService"/>.</summary>
    public ClipboardService(Visual root)
    {
        ArgumentNullException.ThrowIfNull(root);
        _root = root;
    }

    /// <inheritdoc />
    public async Task<string?> GetTextAsync(CancellationToken ct = default)
    {
        _ = ct;
        TopLevel? topLevel = TopLevel.GetTopLevel(_root);
        if (topLevel?.Clipboard is null)
        {
            return null;
        }

        return await topLevel.Clipboard.TryGetTextAsync().ConfigureAwait(true);
    }
}
