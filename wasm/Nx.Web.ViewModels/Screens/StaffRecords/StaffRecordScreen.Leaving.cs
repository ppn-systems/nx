// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>What became of recording that somebody left.</summary>
public enum StaffLeavingOutcome
{
    /// <summary>The date was not saved, and nothing else was tried.</summary>
    NotSaved = 0,

    /// <summary>The date is saved; no lock was asked for.</summary>
    Saved,

    /// <summary>The date is saved and the account is locked.</summary>
    Locked,

    /// <summary>The date is saved and the account is still open.</summary>
    LockFailed,
}

// Recording that somebody left, and locking their account with it.
public sealed partial class StaffRecordScreen
{
    /// <summary>Gets or sets the request that locks an account and ends its sessions; null where none can be sent.</summary>
    public Func<Guid, CancellationToken, Task<OpStatus>>? LockAccount { get; set; }

    /// <summary>Gets or sets the accessor of the caller's own account, which is never locked from here.</summary>
    public Func<Guid>? SelfId { get; set; }

    // The tick as the reader set it by hand; null while it follows the date.
    private bool? _lockByHand;

    /// <summary>
    /// Gets or sets a value indicating whether saving the leaving date locks the account too. Until the reader sets it,
    /// it is ticked only for a date that has come: the lock works at once, and somebody with a later date still works.
    /// </summary>
    public bool LockChoice
    {
        get => _lockByHand ?? StaffMarks.HasLeft(this.Leaving?.Draft.Date ?? 0, StaffDates.Today(_time));
        set => _lockByHand = value;
    }

    /// <summary>Gets the localization key of why the account could not be locked after the date was saved, or null.</summary>
    public string? LockErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the caller may lock the account of the person shown.</summary>
    public bool MayLockAccount => this.CanManage && this.LockAccount is not null && this.AccountLocked != true
        && _can(AdminPermissions.MemberRead) && _can(AdminPermissions.MemberDisable)
        && this.Record is { } record && record.AccountMemberId != Guid.Empty && record.AccountMemberId != this.SelfId?.Invoke();

    /// <summary>Saves the leaving form and, where that was asked for, locks the account: first the date, then the lock.</summary>
    public async Task<StaffLeavingOutcome> SaveLeavingAndLockAsync(CancellationToken ct = default)
    {
        if (this.Leaving is not { } form)
        {
            return StaffLeavingOutcome.NotSaved;
        }

        bool locks = this.LockChoice && form.Draft.Date != 0 && this.MayLockAccount;
        this.LockErrorKey = null;
        if (!await this.SaveLeavingAsync(ct).ConfigureAwait(false))
        {
            return StaffLeavingOutcome.NotSaved;
        }

        return !locks ? StaffLeavingOutcome.Saved
            : await this.LockShownAsync(ct).ConfigureAwait(false) ? StaffLeavingOutcome.Locked
            : StaffLeavingOutcome.LockFailed;
    }

    /// <summary>Tries the lock again after it failed.</summary>
    public async Task<bool> RetryLockAsync(CancellationToken ct = default)
        => this.LockErrorKey is not null && !this.IsBusy && this.MayLockAccount && await this.LockShownAsync(ct).ConfigureAwait(false);

    private async Task<bool> LockShownAsync(CancellationToken ct)
    {
        if (this.LockAccount is not { } send || this.Record is not { } record)
        {
            return false;
        }

        int generation = _generation;
        this.IsBusy = true;
        this.LockErrorKey = null;
        this.Changed?.Invoke();
        string? error;
        try
        {
            OpStatus status = await send(record.AccountMemberId, ct).ConfigureAwait(false);
            error = status == OpStatus.Ok ? null : ScreenErrors.ForStatus(status);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            error = ScreenErrors.ForException(ex);
        }

        if (generation != _generation)
        {
            return false;
        }

        this.IsBusy = false;
        this.LockErrorKey = error;
        if (error is null)
        {
            this.AccountLocked = true;
            await this.LoadAsync(record.RecordId, ct).ConfigureAwait(false);
        }

        this.Changed?.Invoke();
        return error is null;
    }
}
