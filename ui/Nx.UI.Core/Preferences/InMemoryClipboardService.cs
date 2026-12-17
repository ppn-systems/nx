// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Core.Preferences;

/// <summary>
/// In-memory <see cref="IClipboardService"/> for deterministic link suggestion tests.
/// </summary>
public sealed class InMemoryClipboardService : IClipboardService
{
    /// <summary>Simulated clipboard plain text.</summary>
    public string? ClipboardText { get; set; }

    /// <inheritdoc />
    public Task<string?> GetTextAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.ClipboardText);
    }
}
