// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Reads text from the host system clipboard for link suggestion detection.
/// </summary>
public interface IClipboardService
{
    /// <summary>Reads current plain text from the clipboard, or <see langword="null"/> if unavailable.</summary>
    Task<string?> GetTextAsync(CancellationToken ct = default);
}
