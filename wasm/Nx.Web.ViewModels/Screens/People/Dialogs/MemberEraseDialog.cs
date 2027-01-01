// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>Personal-data erasure dialog of the members page (typed confirmation).</summary>
public sealed class MemberEraseDialog
{
    private readonly MemberDialogGate _gate;
    private readonly Func<IComplianceSocketClient?> _compliance;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    /// <param name="compliance">Accessor of the live compliance client (changes after a reconnect).</param>
    public MemberEraseDialog(MemberDialogGate gate, Func<IComplianceSocketClient?> compliance)
    {
        _gate = gate;
        _compliance = compliance;
    }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member whose erase dialog is open, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets the typed-confirmation draft of the erase dialog.</summary>
    public MemberEraseDraft Draft { get; private set; } = new(string.Empty);

    /// <summary>Gets the localization key of the last erase error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the erase dialog; the admin must type the member's e-mail (or name when there is none).</summary>
    public void Open(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.Draft = new MemberEraseDraft(member.Email.Length > 0 ? member.Email : member.DisplayName);
        this.ErrorKey = null;
        this.Target = member;
    }

    /// <summary>Closes the erase dialog and drops the typed text.</summary>
    public void Close()
    {
        this.Target = null;
        this.Draft.Clear();
        this.Draft = new MemberEraseDraft(string.Empty);
    }

    /// <summary>Queues the irreversible erasure. The typed confirmation is cleared right after the call, whatever the outcome.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        MemberRow? target = this.Target;
        if (target is null || !this.Draft.IsConfirmed)
        {
            return false;
        }

        string confirmation = this.Draft.Confirmation.Trim();
        if (!_gate.IsAvailable(_compliance))
        {
            return false;
        }

        this.ErrorKey = null;
        MemberDialogOutcome outcome = await _gate
            .SendAsync(
                _compliance,
                async c =>
                {
                    this.Draft.Clear();
                    (OpStatus status, _) = await c
                        .CreateDataSubjectRequestAsync(DataSubjectRequestKind.MemberErasure, target.MemberId, Guid.Empty, confirmation, ct)
                        .ConfigureAwait(false);
                    return status;
                },
                "Dsr_Erase_Blocked_LegalHold",
                ct)
            .ConfigureAwait(false);
        this.ErrorKey = outcome.ErrorKey;
        if (!outcome.Succeeded)
        {
            return false;
        }

        this.Close();
        return true;
    }
}
