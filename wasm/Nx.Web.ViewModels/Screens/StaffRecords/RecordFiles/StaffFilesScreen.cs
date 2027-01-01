// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;

/// <summary>
/// The files of the record shown, in memory only. Nothing is fetched by looking: viewing and downloading are one request
/// per press, because the server writes each to the activity log.
/// </summary>
public sealed partial class StaffFilesScreen
{
    private readonly StaffRecordScreen _record;
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly IFileTransfer _transfer;
    private readonly StorageOptions _storage;
    private readonly Func<bool> _offline;
    private readonly LoadSequence _loads = new();
    private int _generation;
    private Guid _listOf;
    private bool _named = true;

    /// <summary>Initializes the screen.</summary>
    public StaffFilesScreen(
        StaffRecordScreen record,
        Func<IStaffRecordSocketClient?> client,
        Func<string, bool> can,
        IFileTransfer transfer,
        StorageOptions storage,
        Func<bool> offline)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(transfer);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(offline);
        // The upload reply carries StorageLinkHeaderWire, whose serializer its assembly registers only once some code of
        // it has run. Nothing else on this page runs any, and without it the portal cannot read the reply.
        _ = StorageLinkHeaderWire.Create();
        _record = record;
        _client = client;
        _can = can;
        _transfer = transfer;
        _storage = storage;
        _offline = offline;
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the files, newest first, or null while they were not read.</summary>
    public IReadOnlyList<StaffFile>? Files { get; private set; }

    /// <summary>Gets a value indicating whether the store takes new files, as far as the portal knows.</summary>
    public bool StoreEncrypts { get; private set; } = true;

    /// <summary>Gets the localization key of why the list could not be read, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether files may be added, corrected and deleted.</summary>
    public bool CanManage => _can(AdminPermissions.StaffRecordRead) && _can(AdminPermissions.StaffRecordManage);

    /// <summary>Gets a value indicating whether files may be opened and downloaded.</summary>
    public bool CanReveal => _can(AdminPermissions.StaffRecordRead) && _can(AdminPermissions.StaffRecordReveal);

    /// <summary>Gets a value indicating whether this portal has the address files move to.</summary>
    public bool IsSetUp => _storage.Origin.Length > 0;

    /// <summary>Gets a value indicating whether the configuration was not read, so that the address is not known.</summary>
    public bool IsAddressUnknown => !this.IsSetUp && _storage.IsUnavailable;

    /// <summary>Gets a value indicating whether a file may be chosen for upload.</summary>
    public bool CanUpload => this.CanManage && this.IsSetUp && this.StoreEncrypts && this.Files is not null;

    /// <summary>Gets a value indicating whether something here would be lost by leaving or by another address.</summary>
    public bool IsHolding => this.IsRunning || _uploads.Count > 0 || _leftOld.Count > 0 || this.Edit is not null || this.Deletion is not null;

    /// <summary>Reads the list. A record that was never saved has no files, and nothing is asked.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (!_can(AdminPermissions.StaffRecordRead) || _record.Record is not { } record)
        {
            return;
        }

        if (_listOf != record.RecordId)
        {
            _listOf = record.RecordId;
            this.Files = null;
            this.StoreEncrypts = true;
            _leftOld.Clear();
        }

        _named = this.CanManage || this.CanReveal;
        this.ErrorKey = null;
        if (record.RecordId == Guid.Empty)
        {
            _ = _loads.Begin();
            this.Files = [];
            this.Changed?.Invoke();
            return;
        }

        if (_client() is not { } client)
        {
            return;
        }

        await _loads.RunAsync(
            static _ => { },
            k => this.ErrorKey = k,
            async ticket =>
            {
                (OpStatus status, StaffFileList? list) = await client.ListFilesAsync(record.RecordId, ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status == OpStatus.Ok && list is not null)
                {
                    this.StoreEncrypts = list.StoreEncrypts;
                    this.Files = this.CanManage || this.CanReveal ? list.Files : Unnamed(list.Files);
                    foreach (Guid gone in _leftOld.Keys.Where(id => list.Files.All(f => f.FileId != id)).ToList())
                    {
                        _ = _leftOld.Remove(gone);
                    }
                }
                else
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                }
            },
            ct).ConfigureAwait(false);
        this.Changed?.Invoke();
    }

    /// <summary>The tab or the page is left: what runs stops and what is open closes. The list stays.</summary>
    public void Leave()
    {
        this.StopRun();
        this.ClosePreview();
        this.StopDownloads();
        this.Edit = null;
        this.Deletion = null;
        _leftOld.Clear();
        this.Changed?.Invoke();
    }

    /// <summary>Drops everything from memory; an answer on its way brings nothing back.</summary>
    public void Forget()
    {
        _generation++;
        _ = _loads.Begin();
        this.Leave();
        _listOf = Guid.Empty;
        this.Files = null;
        this.StoreEncrypts = true;
        this.ErrorKey = null;
        this.Changed?.Invoke();
    }

    /// <summary>Follows the rights: what a lost right allowed stops, and names go when nobody may see them.</summary>
    public async Task FollowRightsAsync(CancellationToken ct = default)
    {
        if (!_can(AdminPermissions.StaffRecordRead))
        {
            this.Forget();
            return;
        }

        if (!this.CanReveal)
        {
            this.ClosePreview();
            this.StopDownloads();
        }

        if (!this.CanManage)
        {
            this.StopRun();
            this.Edit = null;
            this.Deletion = null;
            _leftOld.Clear();
        }

        bool named = this.CanManage || this.CanReveal;
        if (named != _named)
        {
            _named = named;
            if (!named && this.Files is { } files)
            {
                this.Files = Unnamed(files);
            }
            else if (named && this.Files is not null)
            {
                await this.LoadAsync(ct).ConfigureAwait(false);
            }
        }

        this.Changed?.Invoke();
    }

    private static List<StaffFile> Unnamed(IReadOnlyList<StaffFile> files)
        => [.. files.Select(static f => f with { Name = string.Empty, UploaderName = string.Empty })];
}
