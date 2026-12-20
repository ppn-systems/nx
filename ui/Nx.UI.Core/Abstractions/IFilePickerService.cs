// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Platform abstraction for picking images/files and saving downloaded attachments.
/// </summary>
public interface IFilePickerService
{
    /// <summary>Opens an image picker (PNG, JPEG, WebP) and returns the selected file, or <see langword="null"/> if cancelled.</summary>
    Task<PickedMediaFile?> PickImageAsync(CancellationToken ct = default);

    /// <summary>Opens a multi-select image picker and returns all selected files.</summary>
    Task<IReadOnlyList<PickedMediaFile>> PickImagesAsync(CancellationToken ct = default);

    /// <summary>Opens a general file picker and returns the selected file, or <see langword="null"/> if cancelled.</summary>
    Task<PickedMediaFile?> PickAttachmentFileAsync(CancellationToken ct = default);

    /// <summary>Opens a multi-select general file picker and returns all selected files.</summary>
    Task<IReadOnlyList<PickedMediaFile>> PickAttachmentFilesAsync(CancellationToken ct = default);

    /// <summary>Opens a folder picker and archives the selected folder into an in-memory <c>.zip</c> attachment.</summary>
    Task<PickedMediaFile?> PickFolderAsZipAsync(CancellationToken ct = default);

    /// <summary>Prompts the user to save <paramref name="data"/> under <paramref name="suggestedFileName"/>.</summary>
    Task<bool> SaveFileAsync(string suggestedFileName, byte[] data, CancellationToken ct = default);

    /// <summary>Prompts the user to save <paramref name="data"/> and returns the saved local path if completed.</summary>
    async Task<string?> SaveFileWithPathAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
        => await this.SaveFileAsync(suggestedFileName, data, ct).ConfigureAwait(true) ? suggestedFileName : null;

    /// <summary>
    /// Reveals <paramref name="existingLocalPath"/> in the OS file manager, or saves <paramref name="data"/>
    /// to the user's Downloads folder first and reveals it.
    /// </summary>
    Task<string?> SaveToDownloadsAndRevealAsync(
        string suggestedFileName,
        byte[] data,
        string? existingLocalPath = null,
        CancellationToken ct = default)
        => Task.FromResult<string?>(existingLocalPath ?? suggestedFileName);

    /// <summary>
    /// Saves <paramref name="data"/> to the user's Downloads folder (or reuses <paramref name="existingLocalPath"/>) WITHOUT revealing it,
    /// and returns the local path, or <see langword="null"/> when nothing could be saved.
    /// </summary>
    Task<string?> SaveToDownloadsAsync(
        string suggestedFileName,
        byte[] data,
        string? existingLocalPath = null,
        CancellationToken ct = default);

    /// <summary>Opens <paramref name="localPath"/> with the operating system default application; returns <see langword="false"/> when it could not be launched.</summary>
    Task<bool> OpenInDefaultAppAsync(string localPath, CancellationToken ct = default);
}
