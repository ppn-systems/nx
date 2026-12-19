// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Personal-data erasure dialog of the members page (typed confirmation).</summary>
public sealed class MemberEraseDialog
{
    private readonly MemberDialogGate _gate;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    public MemberEraseDialog(MemberDialogGate gate) => _gate = gate;

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member whose erase dialog is open, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets the typed-confirmation draft of the erase dialog.</summary>
    public EraseMemberDraft Draft { get; private set; } = new(string.Empty);

    /// <summary>Gets the localization key of the last erase error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the erase dialog; the admin must type the member's e-mail (or name when there is none).</summary>
    public void Open(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.Draft = new EraseMemberDraft(member.Email.Length > 0 ? member.Email : member.DisplayName);
        this.ErrorKey = null;
        this.Target = member;
    }

    /// <summary>Closes the erase dialog and drops the typed text.</summary>
    public void Close()
    {
        this.Target = null;
        this.Draft.Clear();
        this.Draft = new EraseMemberDraft(string.Empty);
    }

    /// <summary>Queues the irreversible erasure. The typed confirmation is cleared right after the call, whatever the outcome.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        MemberRow? target = this.Target;
        if (target is null || !this.Draft.IsConfirmed)
        {
            return false;
        }

        IIdentitySocketClient? client = _gate.TryBegin();
        if (client is null)
        {
            return false;
        }

        this.ErrorKey = null;
        string confirmation = this.Draft.Confirmation.Trim();
        try
        {
            (OpStatus status, _) = await client
                .CreateDataSubjectRequestAsync(DataSubjectRequestKind.MemberErasure, target.MemberId, Guid.Empty, confirmation, ct)
                .ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ErrorKey = status == OpStatus.Conflict ? "Dsr_Erase_Blocked_LegalHold" : ScreenErrors.ForStatus(status);
                return false;
            }

            this.Close();
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.Draft.Clear();
            _gate.End();
        }
    }
}
