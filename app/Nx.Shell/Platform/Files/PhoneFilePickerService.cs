// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Platform.Files.Abstractions;
using Nx.Shell.Services.Storage;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Shell.Platform.Files;

/// <summary>
/// The <see cref="IFilePickerService"/> of a phone. Picking stays with the Avalonia pickers; a received file is saved as a
/// download or through the system save dialog. A phone has no file manager and starts no process: a file is shown in
/// another app only from the account's copies folder (<see cref="VideoPlaybackService"/>).
/// </summary>
internal sealed class PhoneFilePickerService : IFilePickerService
{
    // Packages and profiles only a phone installs, on top of the desktop list.
    private static readonly HashSet<string> s_phoneExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".aab", ".apkm", ".apks", ".ipa", ".mobileconfig", ".mobileprovision", ".xapk",
    };

    private readonly IFilePickerService _pickers;
    private readonly IPhoneFileHandoff _handoff;

    /// <summary>Creates the service over the Avalonia pickers and the handoff of the head.</summary>
    public PhoneFilePickerService(IFilePickerService pickers, IPhoneFileHandoff handoff)
    {
        ArgumentNullException.ThrowIfNull(pickers);
        ArgumentNullException.ThrowIfNull(handoff);
        _pickers = pickers;
        _handoff = handoff;
    }

    /// <inheritdoc />
    public bool IsHandheld => true;

    /// <inheritdoc />
    public bool MayOpen(string fileName) => !IsNeverOpened(VideoPlaybackService.SanitizeFileName(fileName));

    /// <summary>True for an executable, a script or an installable package: it is only ever saved.</summary>
    internal static bool IsNeverOpened(string path)
    {
        string extension = PhoneFileNames.ExtensionOf(path);
        return DesktopFilePickerService.IsExecutableExtension(extension) || s_phoneExecutableExtensions.Contains(extension);
    }

    /// <inheritdoc />
    public Task<PickedMediaFile?> PickImageAsync(CancellationToken ct = default) => _pickers.PickImageAsync(ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<PickedMediaFile>> PickImagesAsync(CancellationToken ct = default) => _pickers.PickImagesAsync(ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<PickedMediaFile>> PickAttachmentFilesAsync(CancellationToken ct = default) => _pickers.PickAttachmentFilesAsync(ct);

    /// <inheritdoc />
    public Task<PickedMediaFile?> PickFolderAsZipAsync(CancellationToken ct = default) => _pickers.PickFolderAsZipAsync(ct);

    /// <inheritdoc />
    public async Task<bool> SaveFileAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
        => await this.SaveToDeviceAsync(suggestedFileName, data, ct).ConfigureAwait(true) is not null;

    /// <inheritdoc />
    public Task<string?> SaveFileWithPathAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
        => this.SaveToDeviceAsync(suggestedFileName, data, ct);

    /// <inheritdoc />
    public Task<string?> SaveToDownloadsAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
        => this.SaveToDeviceAsync(suggestedFileName, data, ct);

    /// <inheritdoc />
    public Task<bool> RevealInFileManagerAsync(string localPath, CancellationToken ct = default) => Task.FromResult(false);

    /// <inheritdoc />
    public Task<bool> OpenInDefaultAppAsync(string localPath, CancellationToken ct = default) => Task.FromResult(false);

    // Empty when saved (a phone gives no path worth remembering), null when the member cancelled.
    private async Task<string?> SaveToDeviceAsync(string suggestedFileName, byte[] data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(suggestedFileName);
        ArgumentNullException.ThrowIfNull(data);

        string name = VideoPlaybackService.SanitizeFileName(suggestedFileName);
        if (await _handoff.TrySaveToDownloadsAsync(name, data, ct).ConfigureAwait(true))
        {
            return string.Empty;
        }

        return await _pickers.SaveFileWithPathAsync(name, data, ct).ConfigureAwait(true) is null ? null : string.Empty;
    }
}
