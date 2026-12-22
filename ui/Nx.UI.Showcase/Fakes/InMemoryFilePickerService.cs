// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Showcase.Fakes;

/// <summary>
/// Deterministic in-memory <see cref="IFilePickerService"/> for headless UI tests.
/// </summary>
public sealed class InMemoryFilePickerService : IFilePickerService
{
    /// <summary>Optional images returned by <see cref="PickImagesAsync"/>.</summary>
    public List<PickedMediaFile> NextImages { get; } = [];

    /// <summary>Optional files returned by <see cref="PickAttachmentFilesAsync"/>.</summary>
    public List<PickedMediaFile> NextFiles { get; } = [];

    /// <summary>Optional zipped folder returned by <see cref="PickFolderAsZipAsync"/>.</summary>
    public PickedMediaFile? NextFolderZip { get; set; }

    /// <summary>Recorded file names saved via <see cref="SaveFileAsync"/> or <see cref="SaveFileWithPathAsync"/>.</summary>
    public List<string> SavedFiles { get; } = [];

    /// <summary>Recorded file names revealed via <see cref="SaveToDownloadsAndRevealAsync"/>.</summary>
    public List<string> RevealedFiles { get; } = [];

    /// <summary>Recorded paths saved via <see cref="SaveToDownloadsAsync"/> (no reveal).</summary>
    public List<string> SavedToDownloads { get; } = [];

    /// <summary>Recorded paths opened via <see cref="OpenInDefaultAppAsync"/>.</summary>
    public List<string> OpenedFiles { get; } = [];

    /// <summary>Number of <see cref="PickImageAsync"/> calls.</summary>
    public int PickImageCalls { get; private set; }

    /// <summary>Number of <see cref="PickImagesAsync"/> calls.</summary>
    public int PickImagesCalls { get; private set; }

    /// <summary>Number of <see cref="PickAttachmentFileAsync"/> calls.</summary>
    public int PickAttachmentFileCalls { get; private set; }

    /// <summary>Number of <see cref="PickAttachmentFilesAsync"/> calls.</summary>
    public int PickAttachmentFilesCalls { get; private set; }

    /// <summary>Number of <see cref="PickFolderAsZipAsync"/> calls.</summary>
    public int PickFolderCalls { get; private set; }

    /// <summary>When set, every pick awaits this source before returning.</summary>
    public TaskCompletionSource? Gate { get; set; }

    private async Task AwaitGateAsync()
    {
        TaskCompletionSource? gate = this.Gate;
        if (gate is not null)
        {
            await gate.Task.ConfigureAwait(true);
        }
    }

    /// <inheritdoc />
    public async Task<PickedMediaFile?> PickImageAsync(CancellationToken ct = default)
    {
        _ = ct;
        this.PickImageCalls++;
        await this.AwaitGateAsync().ConfigureAwait(true);
        return this.NextImages.Count > 0 ? this.NextImages[0] : null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PickedMediaFile>> PickImagesAsync(CancellationToken ct = default)
    {
        _ = ct;
        this.PickImagesCalls++;
        await this.AwaitGateAsync().ConfigureAwait(true);
        return [.. this.NextImages];
    }

    /// <inheritdoc />
    public async Task<PickedMediaFile?> PickAttachmentFileAsync(CancellationToken ct = default)
    {
        _ = ct;
        this.PickAttachmentFileCalls++;
        await this.AwaitGateAsync().ConfigureAwait(true);
        return this.NextFiles.Count > 0 ? this.NextFiles[0] : null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PickedMediaFile>> PickAttachmentFilesAsync(CancellationToken ct = default)
    {
        _ = ct;
        this.PickAttachmentFilesCalls++;
        await this.AwaitGateAsync().ConfigureAwait(true);
        return [.. this.NextFiles];
    }

    /// <inheritdoc />
    public async Task<PickedMediaFile?> PickFolderAsZipAsync(CancellationToken ct = default)
    {
        _ = ct;
        this.PickFolderCalls++;
        await this.AwaitGateAsync().ConfigureAwait(true);
        return this.NextFolderZip;
    }

    /// <inheritdoc />
    public Task<bool> SaveFileAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(suggestedFileName);
        ArgumentNullException.ThrowIfNull(data);
        _ = ct;
        this.SavedFiles.Add(suggestedFileName);
        return Task.FromResult(true);
    }

    /// <inheritdoc />
    public Task<string?> SaveFileWithPathAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(suggestedFileName);
        ArgumentNullException.ThrowIfNull(data);
        _ = ct;
        this.SavedFiles.Add(suggestedFileName);
        return Task.FromResult<string?>("memory://downloads/" + suggestedFileName);
    }

    /// <inheritdoc />
    public Task<string?> SaveToDownloadsAndRevealAsync(
        string suggestedFileName,
        byte[] data,
        string? existingLocalPath = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(suggestedFileName);
        ArgumentNullException.ThrowIfNull(data);
        _ = ct;
        string targetPath = string.IsNullOrWhiteSpace(existingLocalPath)
            ? "memory://downloads/" + suggestedFileName
            : existingLocalPath;
        this.RevealedFiles.Add(targetPath);
        return Task.FromResult<string?>(targetPath);
    }

    /// <inheritdoc />
    public Task<string?> SaveToDownloadsAsync(
        string suggestedFileName,
        byte[] data,
        string? existingLocalPath = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(suggestedFileName);
        ArgumentNullException.ThrowIfNull(data);
        _ = ct;
        string targetPath = string.IsNullOrWhiteSpace(existingLocalPath)
            ? "memory://downloads/" + suggestedFileName
            : existingLocalPath;
        this.SavedToDownloads.Add(targetPath);
        return Task.FromResult<string?>(targetPath);
    }

    /// <inheritdoc />
    public Task<bool> OpenInDefaultAppAsync(string localPath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(localPath);
        _ = ct;
        this.OpenedFiles.Add(localPath);
        return Task.FromResult(true);
    }
}
