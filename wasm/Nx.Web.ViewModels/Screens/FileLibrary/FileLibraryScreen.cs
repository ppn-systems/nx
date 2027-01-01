// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.FileLibrary;

/// <summary>
/// State of the <c>/files</c> page: the figures, the list and the open file, in memory only and gone when the page is
/// left. Single-threaded use.
/// </summary>
public sealed partial class FileLibraryScreen
{
    private readonly Func<IFileLibrarySocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly ILibraryScript _script;
    private readonly StorageOptions _storage;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private readonly List<LibraryFileSnapshot> _files = [];
    private int _list;
    private int _figures;

    /// <summary>Initializes the screen.</summary>
    public FileLibraryScreen(
        Func<IFileLibrarySocketClient?> client,
        Func<string, bool> can,
        ILibraryScript script,
        StorageOptions storage,
        TimeProvider time,
        TimeZoneInfo zone,
        Func<bool> isOffline)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(isOffline);
        _client = client;
        _can = can;
        _script = script;
        _storage = storage;
        _time = time;
        _zone = zone;
        this.Run = new LibraryDeletionRun(client, () => this.CanDelete, isOffline, time);
        this.Run.Changed += () => this.Changed?.Invoke();
        this.Run.Settled += this.OnSettled;
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether the member may see the library at all.</summary>
    public bool CanRead => _can(AdminPermissions.FileLibraryRead);

    /// <summary>Gets a value indicating whether this portal has the address files move from.</summary>
    public bool IsSetUp => _storage.Origin.Length > 0;

    /// <summary>Gets a value indicating whether the configuration was not read, so that the address is not known.</summary>
    public bool IsAddressUnknown => !this.IsSetUp && _storage.IsUnavailable;

    /// <summary>Gets what the list shows.</summary>
    public LibraryFilter Filter { get; private set; } = new();

    /// <summary>Gets the files read so far.</summary>
    public IReadOnlyList<LibraryFileSnapshot> Files => _files;

    /// <summary>Gets a value indicating whether more files follow.</summary>
    public bool HasMore { get; private set; }

    /// <summary>Gets a value indicating whether the server refused the right while the page was in use.</summary>
    public bool IsRefused { get; private set; }

    /// <summary>Gets a value indicating whether the first page is on its way.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a further page is on its way.</summary>
    public bool IsLoadingMore { get; private set; }

    /// <summary>Gets the localization key of why the list could not be read, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the localization key of why the last further page could not be read, or null.</summary>
    public string? MoreErrorKey { get; private set; }

    /// <summary>Gets the figures, or null.</summary>
    public LibraryFiguresSnapshot? Figures { get; private set; }

    /// <summary>Gets the localization key of why the figures could not be read, or null.</summary>
    public string? FiguresErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the file of this id is in the list and loads its picture by itself.</summary>
    public bool LoadsByItself(Guid file) => _files.Exists(f => f.ObjectId == file && LibraryRules.HasSmallPicture(f));

    /// <summary>Reads the first page of <paramref name="filter"/>.</summary>
    public async Task ShowAsync(LibraryFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        this.CloseDetail();

        // Another filter: nothing stays chosen, a question not yet answered goes, and a run ends after its packet.
        this.Choice.Clear();
        this.Run.Stop();
        this.CloseDeletion();
        this.Filter = filter;
        this.IsRefused = false;
        _files.Clear();
        this.HasMore = false;
        this.ErrorKey = null;
        this.MoreErrorKey = null;
        this.IsLoadingMore = false;
        int asked = ++_list;
        if (!this.CanRead)
        {
            this.IsLoading = false;
            return;
        }

        if (filter.HasBadDates)
        {
            this.IsLoading = false;
            this.ErrorKey = "Files_Error_Dates";
            this.Changed?.Invoke();
            return;
        }

        this.IsLoading = true;
        this.Changed?.Invoke();
        (LibraryPageSnapshot? page, string? error) = await this.PageAsync(null, ct).ConfigureAwait(false);
        if (asked != _list)
        {
            return;
        }

        this.IsLoading = false;
        this.ErrorKey = error;
        if (page is not null)
        {
            _files.AddRange(page.Items.Where(f => !_gone.Contains(f.ObjectId)));
            this.HasMore = page.HasMore;
        }

        this.Changed?.Invoke();
    }

    /// <summary>
    /// Reads the page after the last file. After a failure only a press tries again, so that scrolling does not ask over
    /// and over.
    /// </summary>
    public async Task LoadMoreAsync(bool pressed, CancellationToken ct = default)
    {
        if (!this.CanRead || !this.HasMore || this.IsLoading || this.IsLoadingMore
            || (this.MoreErrorKey is not null && !pressed))
        {
            return;
        }

        int asked = _list;
        this.IsLoadingMore = true;
        this.MoreErrorKey = null;
        this.Changed?.Invoke();
        (LibraryPageSnapshot? page, string? error) = await this.PageAsync(_files.Count > 0 ? _files[^1] : null, ct).ConfigureAwait(false);
        if (asked != _list)
        {
            return;
        }

        this.IsLoadingMore = false;
        this.MoreErrorKey = error;
        if (page is not null)
        {
            _files.AddRange(page.Items.Where(f => !_gone.Contains(f.ObjectId) && !_files.Exists(held => held.ObjectId == f.ObjectId)));
            this.HasMore = page.HasMore && page.Items.Count > 0;
        }

        this.Changed?.Invoke();
    }

    /// <summary>Reads the figures. The list does not wait for them.</summary>
    public async Task LoadFiguresAsync(CancellationToken ct = default)
    {
        if (!this.CanRead)
        {
            return;
        }

        int asked = ++_figures;
        this.FiguresErrorKey = null;
        this.Changed?.Invoke();
        LibraryFiguresSnapshot? figures = null;
        string? error = null;
        try
        {
            if (_client() is not { } client)
            {
                error = ScreenErrors.Network;
            }
            else
            {
                LibraryFiguresSnapshot reply = await client.GetFiguresAsync(ct).ConfigureAwait(false);
                if (reply.Status == OpStatus.Forbidden && asked == _figures)
                {
                    this.Refused();
                    return;
                }

                if (reply.Status == OpStatus.Ok)
                {
                    figures = reply;
                }
                else
                {
                    error = ScreenErrors.ForStatus(reply.Status);
                }
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (ScreenErrors.IsForbidden(ex) && asked == _figures)
            {
                this.Refused();
                return;
            }

            error = ScreenErrors.ForException(ex);
        }

        if (asked != _figures)
        {
            return;
        }

        this.Figures = figures ?? this.Figures;
        this.FiguresErrorKey = error;
        this.Changed?.Invoke();
    }

    /// <summary>Drops every row, name and picture and stops what runs; a late answer brings nothing back.</summary>
    public void Forget()
    {
        _list++;
        _figures++;
        this.CloseDetail();
        this.StopDownloads();
        this.DropDeletion();
        _files.Clear();
        this.HasMore = false;
        this.IsLoading = false;
        this.IsLoadingMore = false;
        this.ErrorKey = null;
        this.MoreErrorKey = null;
        this.Figures = null;
        this.FiguresErrorKey = null;
        this.Changed?.Invoke();
    }

    /// <summary>The server says that the right is gone: nothing of the library stays on the page.</summary>
    public void Refused()
    {
        this.Forget();
        this.IsRefused = true;
        this.Changed?.Invoke();
    }

    private async Task<(LibraryPageSnapshot? Page, string? Error)> PageAsync(LibraryFileSnapshot? after, CancellationToken ct)
    {
        if (_client() is not { } client)
        {
            return (null, ScreenErrors.Network);
        }

        int asked = _list;
        try
        {
            LibraryPageSnapshot page = await client.ListAsync(this.Filter.ToQuery(_zone, after), ct).ConfigureAwait(false);
            if (page.Status == OpStatus.Forbidden && asked == _list)
            {
                this.Refused();
                return (null, null);
            }

            return page.Status == OpStatus.Ok ? (page, null) : (null, ScreenErrors.ForStatus(page.Status));
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (ScreenErrors.IsForbidden(ex) && asked == _list)
            {
                this.Refused();
                return (null, null);
            }

            return (null, ScreenErrors.ForException(ex));
        }
    }
}
