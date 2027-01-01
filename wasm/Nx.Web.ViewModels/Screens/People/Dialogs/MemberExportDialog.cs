// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>Personal-data export dialog of the members page.</summary>
/// <param name="gate">Shared busy flag.</param>
/// <param name="compliance">Accessor of the live compliance client (changes after a reconnect).</param>
public sealed class MemberExportDialog(MemberDialogGate gate, Func<IComplianceSocketClient?> compliance)
{

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member whose export dialog is open, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets the localization key of the last export error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the export dialog.</summary>
    public void Open(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.ErrorKey = null;
        this.Target = member;
    }

    /// <summary>Closes the export dialog.</summary>
    public void Close() => this.Target = null;

    /// <summary>Queues a data export for the target member.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        MemberRow? target = this.Target;
        if (target is null)
        {
            return false;
        }

        if (!gate.IsAvailable(compliance))
        {
            return false;
        }

        this.ErrorKey = null;
        MemberDialogOutcome outcome = await gate
            .SendAsync(
                compliance,
                async c => (await c
                    .CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, target.MemberId, Guid.Empty, string.Empty, ct)
                    .ConfigureAwait(false)).Status,
                ct: ct)
            .ConfigureAwait(false);
        this.ErrorKey = outcome.ErrorKey;
        if (!outcome.Succeeded)
        {
            return false;
        }

        this.Target = null;
        return true;
    }
}
