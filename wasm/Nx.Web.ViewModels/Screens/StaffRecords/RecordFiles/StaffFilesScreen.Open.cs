// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;

// Viewing and downloading: one press, one request, and nothing by itself.
public sealed partial class StaffFilesScreen
{
    /// <summary>The image element of the preview.</summary>
    public const string PreviewImage = "staff-file-preview-image";

    private readonly HashSet<Guid> _downloading = [];
    private int _preview;
    private int _downloads;

    /// <summary>Gets the picture open in the preview, or null.</summary>
    public StaffFile? Preview { get; private set; }

    /// <summary>Gets a value indicating whether the open picture is still on its way.</summary>
    public bool IsPreviewLoading { get; private set; }

    /// <summary>Gets the localization key of why the picture is not shown, or null.</summary>
    public string? PreviewErrorKey { get; private set; }

    /// <summary>Gets the file the last download was refused for.</summary>
    public Guid DownloadRefused { get; private set; }

    /// <summary>Gets the localization key of why the last download did not happen, or null.</summary>
    public string? DownloadErrorKey { get; private set; }

    /// <summary>Returns whether a download of this file is running.</summary>
    public bool IsDownloading(Guid fileId) => _downloading.Contains(fileId);

    /// <summary>Opens a picture. Audited by the server, so asked once and never again on its own.</summary>
    public async Task OpenAsync(StaffFile file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (_client() is not { } client || !this.CanReveal || !this.IsSetUp || this.Preview is not null || !StaffFileRules.IsPicture(file.ContentType))
        {
            return;
        }

        int asked = ++_preview;
        this.Preview = file;
        this.IsPreviewLoading = true;
        this.PreviewErrorKey = null;
        this.Changed?.Invoke();
        string? error;
        try
        {
            StaffFileLink link = await client.OpenFileAsync(file.FileId, ct).ConfigureAwait(false);
            if (asked != _preview)
            {
                return;
            }

            if (link.Status != OpStatus.Ok)
            {
                error = KeyForLink(link.Status);
            }
            else
            {
                TransferResult shown = await _transfer.ShowAsync(link.Url, PreviewImage, StaffFileLimits.MaxBytes, ct).ConfigureAwait(false);
                if (asked != _preview)
                {
                    // Closed meanwhile: nothing of it stays.
                    await _transfer.ClearAsync(PreviewImage, ct).ConfigureAwait(false);
                    return;
                }

                error = KeyFor(shown);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (asked != _preview)
            {
                return;
            }

            error = ScreenErrors.ForException(ex);
        }

        this.IsPreviewLoading = false;
        this.PreviewErrorKey = error;
        this.Changed?.Invoke();
    }

    /// <summary>Closes the preview, stops the load and empties the picture.</summary>
    public void ClosePreview()
    {
        _preview++;
        if (this.Preview is null)
        {
            return;
        }

        _ = _transfer.StopAsync(TransferGroup.Show);
        _ = _transfer.ClearAsync(PreviewImage);
        this.Preview = null;
        this.IsPreviewLoading = false;
        this.PreviewErrorKey = null;
        this.Changed?.Invoke();
    }

    /// <summary>
    /// Downloads a file: a request of its own, also from the preview. <paramref name="fallbackName"/> names a file that
    /// has none.
    /// </summary>
    public async Task DownloadAsync(StaffFile file, string fallbackName, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (_client() is not { } client || !this.CanReveal || !this.IsSetUp || !_downloading.Add(file.FileId))
        {
            return;
        }

        int asked = _downloads;
        this.DownloadRefused = Guid.Empty;
        this.DownloadErrorKey = null;
        this.Changed?.Invoke();
        string? error;
        try
        {
            StaffFileLink link = await client.DownloadFileAsync(file.FileId, ct).ConfigureAwait(false);
            if (asked != _downloads)
            {
                return;
            }

            error = link.Status != OpStatus.Ok
                ? KeyForLink(link.Status)
                : KeyFor(await _transfer.SaveAsync(link.Url, file.Name, file.ContentType, fallbackName, StaffFileLimits.MaxBytes, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            error = ScreenErrors.ForException(ex);
        }

        if (asked != _downloads)
        {
            return;
        }

        _ = _downloading.Remove(file.FileId);
        if (error is not null)
        {
            this.DownloadRefused = file.FileId;
            this.DownloadErrorKey = error;
        }

        this.Changed?.Invoke();
    }

    private void StopDownloads()
    {
        _downloads++;
        _downloading.Clear();
        this.DownloadRefused = Guid.Empty;
        this.DownloadErrorKey = null;
        _ = _transfer.StopAsync(TransferGroup.Save);
        _ = _transfer.ReleaseAsync();
    }

    private static string KeyForLink(OpStatus status)
        => status == OpStatus.NotFound ? "StaffFile_Error_Gone"
            : status == OpStatus.Unavailable ? "StaffFile_Error_StoreAway"
            : ScreenErrors.ForStatus(status);

    private static string? KeyFor(TransferResult result)
        => result switch
        {
            TransferResult.Done or TransferResult.Stopped => null,
            TransferResult.ForeignOrigin => "StaffFile_Error_OtherServer",
            TransferResult.TooLarge or TransferResult.WrongType or TransferResult.Failed => "StaffFile_Error_Read",
            _ => "StaffFile_Error_Read",
        };
}
