// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Lock / unlock confirmation dialog of the members page.</summary>
public sealed class MemberLockDialog
{
    private readonly MemberDialogGate _gate;
    private readonly Action<MemberRow, MemberRow> _replaceRow;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    /// <param name="replaceRow">Replaces a row of the member list.</param>
    public MemberLockDialog(MemberDialogGate gate, Action<MemberRow, MemberRow> replaceRow)
    {
        _gate = gate;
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

        IIdentitySocketClient? client = _gate.TryBegin();
        if (client is null)
        {
            return false;
        }

        bool disable = target.Status != MemberStatus.Disabled;
        this.ErrorKey = null;
        try
        {
            OpStatus status = await client.SetMemberDisabledAsync(target.MemberId, disable, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ErrorKey = status == OpStatus.Conflict ? "MemberAdmin_Error_LastOwner" : ScreenErrors.ForStatus(status);
                return false;
            }

            _replaceRow(target, target with { Status = disable ? MemberStatus.Disabled : MemberStatus.Active, ActiveSessionCount = disable ? 0 : target.ActiveSessionCount });
            this.Target = null;
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            _gate.End();
        }
    }
}
