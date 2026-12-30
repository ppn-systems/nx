// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The pick of an account for a record. Whoever may read the administrative list picks from it, waiting and locked accounts
/// included; whoever only reads the directory picks through the member search, which finds active members only.
/// </summary>
public sealed class StaffAccountPicker : IDisposable
{
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<IStaffRecordSocketClient?> _staff;
    private readonly Func<string, bool> _can;
    private IReadOnlyList<AdminMemberSnapshot> _all = [];
    private int _generation;

    /// <summary>Initializes a closed picker.</summary>
    public StaffAccountPicker(
        Func<IMemberSocketClient?> members,
        Func<IStaffRecordSocketClient?> staff,
        Func<string, bool> can,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(staff);
        ArgumentNullException.ThrowIfNull(can);
        _members = members;
        _staff = staff;
        _can = can;
        this.Search = new MemberSearch(members, time);
        this.Search.Changed += this.OnSearchChanged;
        this.Records = new StaffAccountRecords(staff, can);
        this.Records.Changed += this.RaiseChanged;
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether the signed-in member can link an account at all.</summary>
    public bool CanLink => _can(AdminPermissions.StaffRecordRead) && _can(AdminPermissions.StaffRecordManage) && _can(AdminPermissions.MemberRead);

    /// <summary>Gets a value indicating whether the pick is from the administrative list.</summary>
    public bool UsesAdminList => MemberReading.CanReadAdminList(_can);

    /// <summary>Gets the member search of a member who may not read the administrative list.</summary>
    public MemberSearch Search { get; }

    /// <summary>Gets which of the accounts have a record.</summary>
    public StaffAccountRecords Records { get; }

    /// <summary>Gets a value indicating whether the picker is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the record an account is picked for.</summary>
    public Guid RecordId { get; private set; }

    /// <summary>Gets or sets the text that narrows the administrative list.</summary>
    public string Filter { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether the administrative list is on its way.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a link is being made.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of the last failure, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the accounts of the administrative list that match <see cref="Filter"/>, erased ones left out.</summary>
    public IReadOnlyList<AdminMemberSnapshot> Accounts
    {
        get
        {
            string query = VietnameseText.FoldQuery(this.Filter);
            return
            [
                .. _all.Where(m => query.Length == 0
                    || VietnameseText.ContainsPrefolded(VietnameseText.Fold(m.DisplayName), query)
                    || VietnameseText.ContainsPrefolded(VietnameseText.Fold(m.Email), query)),
            ];
        }
    }

    /// <summary>Opens the picker for <paramref name="recordId"/>.</summary>
    public async Task OpenAsync(Guid recordId, CancellationToken ct = default)
    {
        if (!this.CanLink)
        {
            return;
        }

        this.Close();
        this.IsOpen = true;
        this.RecordId = recordId;
        if (!this.UsesAdminList)
        {
            await this.Search.OpenAsync().ConfigureAwait(false);
            return;
        }

        IMemberSocketClient? client = _members();
        if (client is null)
        {
            return;
        }

        int generation = _generation;
        this.IsLoading = true;
        this.RaiseChanged();
        try
        {
            (OpStatus status, IReadOnlyList<AdminMemberSnapshot> all) = await client.ListMembersForAdminAsync(ct).ConfigureAwait(false);
            if (generation != _generation)
            {
                return;
            }

            if (status != OpStatus.Ok)
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
                return;
            }

            // An erased account takes no record: its name and e-mail are gone.
            _all = [.. all.Where(static m => !(m.Status == MemberStatus.Disabled && m.DisplayName.Length == 0 && m.Email.Length == 0))];
            await this.Records.EnsureAsync(_all.Select(static m => m.MemberId), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (generation == _generation)
            {
                this.ErrorKey = ScreenErrors.ForException(ex);
            }
        }
        finally
        {
            if (generation == _generation)
            {
                this.IsLoading = false;
                this.RaiseChanged();
            }
        }
    }

    /// <summary>Closes the picker and drops what it holds.</summary>
    public void Close()
    {
        _generation++;
        this.IsOpen = false;
        this.IsBusy = false;
        this.IsLoading = false;
        this.ErrorKey = null;
        this.Filter = string.Empty;
        _all = [];
        this.Search.Close();
        this.Records.Clear();
    }

    /// <summary>Links the record to <paramref name="accountId"/>.</summary>
    /// <returns>Whether it is linked; the picker is closed then.</returns>
    public async Task<bool> LinkAsync(Guid accountId, CancellationToken ct = default)
    {
        if (!this.IsOpen || this.IsBusy || !this.CanLink || this.Records.StateOf(accountId) == StaffAccountState.Linked)
        {
            return false;
        }

        int generation = _generation;
        this.IsBusy = true;
        this.ErrorKey = null;
        this.RaiseChanged();
        string? error = await StaffLinking.LinkAsync(_staff(), this.RecordId, accountId, ct).ConfigureAwait(false);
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

        this.RaiseChanged();
        return error is null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Close();
        this.Search.Dispose();
    }

    private void OnSearchChanged()
    {
        if (this.IsOpen)
        {
            _ = this.Records.EnsureAsync(this.Search.Results.Select(static m => m.MemberId));
        }

        this.RaiseChanged();
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
