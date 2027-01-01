// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>Lock / unlock confirmation dialog of the members page.</summary>
public sealed class MemberLockDialog
{
    private readonly MemberDialogGate _gate;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Action<MemberRow, MemberRow> _replaceRow;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    /// <param name="members">Accessor of the live members client (changes after a reconnect).</param>
    /// <param name="replaceRow">Replaces a row of the member list.</param>
    public MemberLockDialog(MemberDialogGate gate, Func<IMemberSocketClient?> members, Action<MemberRow, MemberRow> replaceRow)
    {
        _gate = gate;
        _members = members;
        _replaceRow = replaceRow;
    }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member awaiting lock or unlock confirmation, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets the localization key of the last lock error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the lock (or unlock) confirmation for <paramref name="member"/>.</summary>
    public void Open(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.ErrorKey = null;
        this.Target = member;
    }

    /// <summary>Closes the lock confirmation.</summary>
    public void Close() => this.Target = null;

    /// <summary>Locks the target, or unlocks it when it is already disabled; updates the row on success.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        MemberRow? target = this.Target;
        if (target is null)
        {
            return false;
        }

        bool disable = target.Status != MemberStatus.Disabled;
        if (!_gate.IsAvailable(_members))
        {
            return false;
        }

        this.ErrorKey = null;
        MemberDialogOutcome outcome = await _gate
            .SendAsync(_members, c => c.SetMemberDisabledAsync(target.MemberId, disable, ct), "MemberAdmin_Error_LastOwner", ct)
            .ConfigureAwait(false);
        this.ErrorKey = outcome.ErrorKey;
        if (!outcome.Succeeded)
        {
            return false;
        }

        _replaceRow(target, target with { Status = disable ? MemberStatus.Disabled : MemberStatus.Active, ActiveSessionCount = disable ? 0 : target.ActiveSessionCount });
        this.Target = null;
        return true;
    }
}
