// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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

    /// <inheritdoc />
    public Task<PickedMediaFile?> PickImageAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.NextImages.Count > 0 ? this.NextImages[0] : null);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PickedMediaFile>> PickImagesAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<PickedMediaFile>>([.. this.NextImages]);
    }

    /// <inheritdoc />
    public Task<PickedMediaFile?> PickAttachmentFileAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.NextFiles.Count > 0 ? this.NextFiles[0] : null);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PickedMediaFile>> PickAttachmentFilesAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<PickedMediaFile>>([.. this.NextFiles]);
    }

    /// <inheritdoc />
    public Task<PickedMediaFile?> PickFolderAsZipAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.NextFolderZip);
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
}
