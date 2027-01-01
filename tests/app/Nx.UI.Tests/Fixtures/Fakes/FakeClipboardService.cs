// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>
/// In-memory <see cref="IClipboardService"/> for deterministic link suggestion tests.
/// </summary>
public sealed class FakeClipboardService : IClipboardService
{
    /// <summary>Simulated clipboard plain text.</summary>
    public string? ClipboardText { get; set; }

    /// <summary>Simulated clipboard images or files.</summary>
    public List<PickedMediaFile> ClipboardMediaFiles { get; } = [];

    /// <inheritdoc />
    public Task<string?> GetTextAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.ClipboardText);
    }

    /// <inheritdoc />
    public Task SetTextAsync(string text, CancellationToken ct = default)
    {
        _ = ct;
        this.ClipboardText = text;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetImageAsync(byte[] imageBytes, CancellationToken ct = default)
    {
        _ = ct;
        if (imageBytes is { Length: > 0 })
        {
            PickedMediaFile item = new()
            {
                FileName = "clipboard-image.png",
                ContentType = "image/png",
                Data = [.. imageBytes],
            };
            if (this.ClipboardMediaFiles.Count > 0)
            {
                this.ClipboardMediaFiles[0] = item;
            }
            else
            {
                this.ClipboardMediaFiles.Add(item);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PickedMediaFile>> GetMediaFilesAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<PickedMediaFile>>([.. this.ClipboardMediaFiles]);
    }
}
