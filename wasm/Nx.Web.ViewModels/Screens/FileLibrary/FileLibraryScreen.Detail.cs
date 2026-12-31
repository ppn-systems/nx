// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.ViewModels.Screens.FileLibrary;

// The open file. Opening and downloading are each one request, because each is written to the activity log.
public sealed partial class FileLibraryScreen
{
    /// <summary>The canvas of the dialog.</summary>
    public const string PictureId = "files-picture";

    /// <summary>How long a step must rest before the file it reached is asked for.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(300);

    private readonly HashSet<Guid> _downloading = [];
    private int _detail;
    private int _downloads;

    /// <summary>Gets the file in the dialog, or null.</summary>
    public LibraryFileSnapshot? Selected { get; private set; }

    /// <summary>Gets a value indicating whether the picture of the open file is still on its way.</summary>
    public bool IsPictureLoading { get; private set; }

    /// <summary>Gets the localization key of why the picture is not shown, or null.</summary>
    public string? PictureErrorKey { get; private set; }

    /// <summary>Gets the name of the member of a customer group who sent the open file, once a reply gave it.</summary>
    public string SenderName { get; private set; } = string.Empty;

    /// <summary>Gets the localization key of why the last download did not happen, or null.</summary>
    public string? DownloadErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether there is a file before the open one.</summary>
    public bool HasPrevious => this.Index > 0;

    /// <summary>Gets a value indicating whether there is a file after the open one, on this page or the next.</summary>
    public bool HasNext => this.Index >= 0 && (this.Index < _files.Count - 1 || this.HasMore);

    /// <summary>Gets a value indicating whether the open file is being downloaded.</summary>
    public bool IsDownloading => this.Selected is { } file && _downloading.Contains(file.ObjectId);

    private int Index => this.Selected is { } file ? _files.FindIndex(f => f.ObjectId == file.ObjectId) : -1;

    /// <summary>Opens a file.</summary>
    public async Task OpenAsync(LibraryFileSnapshot file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!this.CanRead)
        {
            return;
        }

        int asked = this.Select(file);
        await this.ShowPictureAsync(asked, ct).ConfigureAwait(false);
    }

    /// <summary>Goes to the file before (-1) or after (1) the open one, reading the next page at the end.</summary>
    public async Task StepAsync(int step, CancellationToken ct = default)
    {
        int index = this.Index;
        if (index < 0 || index + step < 0)
        {
            return;
        }

        int before = _detail;
        if (index + step >= _files.Count)
        {
            await this.LoadMoreAsync(true, ct).ConfigureAwait(false);
            if (before != _detail || index + step >= _files.Count)
            {
                return;
            }
        }

        int asked = this.Select(_files[index + step]);
        if (this.IsPictureLoading)
        {
            await Task.Delay(Rest, _time, ct).ConfigureAwait(false);
        }

        await this.ShowPictureAsync(asked, ct).ConfigureAwait(false);
    }

    /// <summary>Asks for the picture of the open file again, after a failure.</summary>
    public async Task RetryPictureAsync(CancellationToken ct = default)
    {
        if (this.Selected is not { } file || this.IsPictureLoading || this.PictureErrorKey is null)
        {
            return;
        }

        int asked = this.Select(file);
        await this.ShowPictureAsync(asked, ct).ConfigureAwait(false);
    }

    /// <summary>Closes the dialog, stops the picture and empties the canvas.</summary>
    public void CloseDetail()
    {
        _detail++;
        if (this.Selected is null)
        {
            return;
        }

        this.Selected = null;
        this.IsPictureLoading = false;
        this.PictureErrorKey = null;
        this.DownloadErrorKey = null;
        this.SenderName = string.Empty;
        _ = _script.CloseAsync();
        this.Changed?.Invoke();
    }

    /// <summary>Saves the open file: a request of its own. <paramref name="fallbackName"/> names a file that has no name.</summary>
    public async Task DownloadAsync(string fallbackName, CancellationToken ct = default)
    {
        if (this.Selected is not { } file || LibraryRules.Access(file) != LibraryAccess.Open || !this.CanRead || !this.IsSetUp
            || _client() is not { } client || !_downloading.Add(file.ObjectId))
        {
            return;
        }

        int asked = _downloads;
        this.DownloadErrorKey = null;
        this.Changed?.Invoke();
        string? error;
        try
        {
            LibraryLinksSnapshot reply = await client.GetLinksAsync([file.ObjectId], LibraryLinkIntent.Download, ct).ConfigureAwait(false);
            if (asked != _downloads)
            {
                return;
            }

            if (reply.Status == OpStatus.Forbidden)
            {
                this.Refused();
                return;
            }

            LibraryLinkSnapshot? link = reply.Status == OpStatus.Ok && reply.Links.Count > 0 ? reply.Links[0] : null;
            if (link is not { Status: OpStatus.Ok })
            {
                OpStatus status = link?.Status ?? reply.Status;
                error = status == OpStatus.Forbidden ? "Files_Error_NoDownload" : KeyForLink(status);
            }
            else
            {
                if (this.Selected?.ObjectId == file.ObjectId && link.SenderName.Length > 0)
                {
                    this.SenderName = link.SenderName;
                }

                error = KeyFor(await _script.SaveAsync(link.Url, link.FileName, file.ContentType, fallbackName).ConfigureAwait(false));
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            error = ScreenErrors.ForException(ex);
        }

        if (asked != _downloads)
        {
            return;
        }

        _ = _downloading.Remove(file.ObjectId);
        if (this.Selected?.ObjectId == file.ObjectId)
        {
            this.DownloadErrorKey = error;
        }

        this.Changed?.Invoke();
    }

    private void StopDownloads()
    {
        _downloads++;
        _downloading.Clear();
        this.DownloadErrorKey = null;
    }

    // Nothing of the file before stays: its picture goes before the facts of the next are drawn.
    private int Select(LibraryFileSnapshot file)
    {
        int asked = ++_detail;
        _ = _script.CloseAsync();
        this.Selected = file;
        this.IsPictureLoading = this.IsSetUp && LibraryRules.HasShownPicture(file);
        this.PictureErrorKey = null;
        this.DownloadErrorKey = null;
        this.SenderName = string.Empty;
        this.Changed?.Invoke();
        return asked;
    }

    private async Task ShowPictureAsync(int asked, CancellationToken ct)
    {
        if (asked != _detail || !this.IsPictureLoading || this.Selected is not { } file || _client() is not { } client)
        {
            return;
        }

        string? error;
        try
        {
            LibraryLinksSnapshot reply = await client.GetLinksAsync([file.ObjectId], LibraryLinkIntent.Open, ct).ConfigureAwait(false);
            if (asked != _detail)
            {
                return;
            }

            if (reply.Status == OpStatus.Forbidden)
            {
                this.Refused();
                return;
            }

            LibraryLinkSnapshot? link = reply.Status == OpStatus.Ok && reply.Links.Count > 0 ? reply.Links[0] : null;
            if (link is not { Status: OpStatus.Ok })
            {
                error = KeyForLink(link?.Status ?? reply.Status);
            }
            else
            {
                this.SenderName = link.SenderName;
                this.Changed?.Invoke();
                LibraryPicture shown = await _script.OpenAsync(PictureId, file.ObjectId, link.Url).ConfigureAwait(false);
                if (asked != _detail)
                {
                    return;
                }

                error = shown switch
                {
                    LibraryPicture.Drawn or LibraryPicture.Stopped => null,
                    LibraryPicture.Unreadable => "Files_Error_Unreadable",
                    LibraryPicture.ForeignOrigin => "Files_Error_OtherServer",
                    LibraryPicture.Failed => "Files_Error_Read",
                    _ => "Files_Error_Read",
                };
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (asked != _detail)
            {
                return;
            }

            error = ScreenErrors.ForException(ex);
        }

        this.IsPictureLoading = false;
        this.PictureErrorKey = error;
        this.Changed?.Invoke();
    }

    private static string KeyForLink(OpStatus status)
        => status == OpStatus.NotFound ? "Files_Error_Gone"
            : status == OpStatus.Unavailable ? "Files_Error_Busy"
            : status == OpStatus.RateLimited ? "Files_Limit"
            : ScreenErrors.ForStatus(status);

    private static string? KeyFor(TransferResult result)
        => result switch
        {
            TransferResult.Done or TransferResult.Stopped => null,
            TransferResult.ForeignOrigin => "Files_Error_OtherServer",
            TransferResult.TooLarge or TransferResult.WrongType or TransferResult.Failed => "Files_Error_Read",
            _ => "Files_Error_Read",
        };
}
