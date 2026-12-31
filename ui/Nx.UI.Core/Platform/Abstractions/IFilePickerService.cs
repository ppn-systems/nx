// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Platform.Abstractions;

/// <summary>
/// Platform abstraction for picking images/files and saving downloaded attachments.
/// </summary>
public interface IFilePickerService
{
    /// <summary>
    /// True on a phone: there is no file manager, a file is opened from the account's copies folder instead of a saved
    /// one, and saving gives no path to remember.
    /// </summary>
    bool IsHandheld { get; }

    /// <summary>
    /// False for a kind of file a phone never hands to another app (an installable package, a script); it can only be
    /// saved. Always true on the desktop, where <see cref="OpenInDefaultAppAsync"/> decides.
    /// </summary>
    bool MayOpen(string fileName);

    /// <summary>Opens an image picker (PNG, JPEG, WebP) and returns the selected file, or <see langword="null"/> if cancelled.</summary>
    Task<PickedMediaFile?> PickImageAsync(CancellationToken ct = default);

    /// <summary>Opens a multi-select image picker and returns all selected files.</summary>
    Task<IReadOnlyList<PickedMediaFile>> PickImagesAsync(CancellationToken ct = default);

    /// <summary>Opens a multi-select general file picker and returns all selected files.</summary>
    Task<IReadOnlyList<PickedMediaFile>> PickAttachmentFilesAsync(CancellationToken ct = default);

    /// <summary>Opens a folder picker and archives the selected folder into an in-memory <c>.zip</c> attachment; returns <see langword="null"/> when cancelled or when the folder is refused as too large.</summary>
    Task<PickedMediaFile?> PickFolderAsZipAsync(CancellationToken ct = default);

    /// <summary>
    /// Prompts the user to save <paramref name="data"/> under <paramref name="suggestedFileName"/>; false when the
    /// dialog was cancelled. Throws when the file could not be written whole.
    /// </summary>
    Task<bool> SaveFileAsync(string suggestedFileName, byte[] data, CancellationToken ct = default);

    /// <summary>
    /// As <see cref="SaveFileAsync"/>, returning the local path: <see langword="null"/> when cancelled, empty when the
    /// file was saved where the platform gives no local path.
    /// </summary>
    Task<string?> SaveFileWithPathAsync(string suggestedFileName, byte[] data, CancellationToken ct = default);

    /// <summary>
    /// Saves <paramref name="data"/> as a new file in the user's Downloads folder and returns its path. Throws, or
    /// returns <see langword="null"/>, when the file could not be written whole.
    /// </summary>
    Task<string?> SaveToDownloadsAsync(string suggestedFileName, byte[] data, CancellationToken ct = default);

    /// <summary>Shows <paramref name="localPath"/> in the OS file manager; false when it could not be shown.</summary>
    Task<bool> RevealInFileManagerAsync(string localPath, CancellationToken ct = default);

    /// <summary>Opens <paramref name="localPath"/> with the operating system default application; returns <see langword="false"/> when it could not be launched.</summary>
    Task<bool> OpenInDefaultAppAsync(string localPath, CancellationToken ct = default);
}
