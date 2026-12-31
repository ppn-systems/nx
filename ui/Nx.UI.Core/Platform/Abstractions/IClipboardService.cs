// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Platform.Abstractions;

/// <summary>
/// Reads text from the host system clipboard for link suggestion detection.
/// </summary>
public interface IClipboardService
{
    /// <summary>Reads current plain text from the clipboard, or <see langword="null"/> if unavailable.</summary>
    Task<string?> GetTextAsync(CancellationToken ct = default);

    /// <summary>Writes plain <paramref name="text"/> to the system clipboard.</summary>
    Task SetTextAsync(string text, CancellationToken ct = default);

    /// <summary>Writes PNG/image <paramref name="imageBytes"/> to the system clipboard.</summary>
    Task SetImageAsync(byte[] imageBytes, CancellationToken ct = default);

    /// <summary>Reads any images or files currently stored on the clipboard.</summary>
    Task<IReadOnlyList<PickedMediaFile>> GetMediaFilesAsync(CancellationToken ct = default);
}
