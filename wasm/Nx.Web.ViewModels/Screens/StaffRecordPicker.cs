// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The search over all records that picks one: to link an account to, starting with the account's name, or as the direct
/// manager.
/// </summary>
public sealed class StaffRecordPicker
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private int _generation;

    /// <summary>Initializes a closed picker.</summary>
    public StaffRecordPicker(Func<IStaffRecordSocketClient?> client, Func<string, bool> can, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        this.List = new StaffListScreen(client, can, time);
        this.CanManage = () => can(AdminPermissions.StaffRecordRead) && can(AdminPermissions.StaffRecordManage);
    }

    /// <summary>Gets the rows and their states.</summary>
    public StaffListScreen List { get; }

    /// <summary>Gets a value indicating whether the picker is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the account a record is picked for, or empty.</summary>
    public Guid AccountId { get; private set; }

    /// <summary>Gets a value indicating whether a link is being made.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of why the last link failed, or null.</summary>
    public string? ErrorKey { get; private set; }

    private Func<bool> CanManage { get; }

    /// <summary>Opens the search over all records, starting with <paramref name="name"/>.</summary>
    public Task OpenAsync(string name = "", Guid accountId = default, CancellationToken ct = default)
    {
        this.Close();
        this.IsOpen = true;
        this.AccountId = accountId;
        this.List.SetSearchNow(name);
        return this.List.ShowAsync(new StaffListFilter(StaffEmploymentFilter.All), ct);
    }

    /// <summary>Closes the picker and drops what it holds.</summary>
    public void Close()
    {
        _generation++;
        this.IsOpen = false;
        this.IsBusy = false;
        this.ErrorKey = null;
        this.AccountId = Guid.Empty;
        this.List.Clear();
    }

    /// <summary>Links <see cref="AccountId"/> to the record of <paramref name="row"/>.</summary>
    /// <returns>Whether it is linked; the picker is closed then.</returns>
    public async Task<bool> LinkAsync(StaffRecordRow row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!this.IsOpen || this.IsBusy || row.IsLinked || this.AccountId == Guid.Empty || !this.CanManage())
        {
            return false;
        }

        int generation = _generation;
        this.IsBusy = true;
        this.ErrorKey = null;
        string? error = await StaffLinking.LinkAsync(_client(), row.RecordId, this.AccountId, ct).ConfigureAwait(false);
        if (generation != _generation)
        {
            return false;
        }

        this.IsBusy = false;
        this.ErrorKey = error;
        if (error is null)
        {
            this.Close();
        }

        return error is null;
    }
}
