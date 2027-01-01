// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens.People.Dialogs;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>
/// Dialog of the data-requests page that exports or anonymises one Zalo group sender. The administrator types the provider
/// user id the data subject states; the id and the typed confirmation are personal data, so they are cleared on success and
/// on close and are never written to storage or logs.
/// </summary>
/// <param name="gate">Shared busy flag.</param>
/// <param name="compliance">Accessor of the live compliance client (changes after a reconnect).</param>
public sealed class GroupSenderRequestDialog(MemberDialogGate gate, Func<IComplianceSocketClient?> compliance)
{
    private string _providerUserId = string.Empty;
    private string _confirmation = string.Empty;

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the channel accounts that support group conversations.</summary>
    public IReadOnlyList<ChannelAccountSnapshot> Accounts { get; private set; } = [];

    /// <summary>Gets or sets the selected channel account, or <see cref="Guid.Empty"/>.</summary>
    public Guid SelectedAccountId { get; set; }

    /// <summary>Gets or sets the provider user id the data subject states.</summary>
    public string ProviderUserId
    {
        get => _providerUserId;
        set => _providerUserId = value ?? string.Empty;
    }

    /// <summary>Gets or sets the request kind: <see cref="DataSubjectRequestKind.GroupSenderExport"/> or <see cref="DataSubjectRequestKind.GroupSenderErasure"/>.</summary>
    public DataSubjectRequestKind Kind { get; set; } = DataSubjectRequestKind.GroupSenderExport;

    /// <summary>Gets or sets the typed confirmation (erasure only; must equal the provider id).</summary>
    public string Confirmation
    {
        get => _confirmation;
        set => _confirmation = value ?? string.Empty;
    }

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a dialog request is in flight.</summary>
    public bool IsBusy => gate.IsBusy;

    /// <summary>Gets a value indicating whether the request can be sent.</summary>
    public bool CanSubmit
    {
        get
        {
            string id = _providerUserId.Trim();
            if (this.SelectedAccountId == Guid.Empty
                || id.Length == 0
                || id.Length > Nx.Contracts.Identity.DataSubjects.C2S.CreateDataSubjectRequest.MaxTargetProviderUserId
                || !this.Accounts.Any(a => a.ChannelAccountId == this.SelectedAccountId))
            {
                return false;
            }

            return this.Kind == DataSubjectRequestKind.GroupSenderExport
                || (this.Kind == DataSubjectRequestKind.GroupSenderErasure && string.Equals(_confirmation.Trim(), id, StringComparison.Ordinal));
        }
    }

    /// <summary>Opens the dialog over the channel accounts that support group conversations.</summary>
    public void Open(IReadOnlyList<ChannelAccountSnapshot> accounts, string? errorKey = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        this.Accounts = [.. accounts.Where(static a => ChannelCapabilitiesTable.For(a.Kind).Groups)];
        this.SelectedAccountId = this.Accounts.Count == 1 ? this.Accounts[0].ChannelAccountId : Guid.Empty;
        this.Kind = DataSubjectRequestKind.GroupSenderExport;
        this.ErrorKey = errorKey;
        this.Clear();
        this.IsOpen = true;
    }

    /// <summary>Closes the dialog and forgets the typed id and confirmation.</summary>
    public void Close()
    {
        this.IsOpen = false;
        this.Clear();
    }

    /// <summary>Sends the request; returns true when it was queued (the dialog then closes).</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        if (!this.IsOpen || !this.CanSubmit || !gate.IsAvailable(compliance))
        {
            return false;
        }

        DataSubjectRequestKind kind = this.Kind;
        Guid account = this.SelectedAccountId;
        string id = _providerUserId.Trim();
        string confirmation = kind == DataSubjectRequestKind.GroupSenderErasure ? _confirmation.Trim() : string.Empty;

        this.ErrorKey = null;
        MemberDialogOutcome outcome = await gate
            .SendAsync(
                compliance,
                async c => (await c.CreateGroupSenderRequestAsync(kind, account, id, confirmation, ct).ConfigureAwait(false)).Status,
                conflictKey: "Dsr_Erase_Blocked_LegalHold",
                ct: ct)
            .ConfigureAwait(false);
        this.ErrorKey = outcome.ErrorKey;
        if (!outcome.Succeeded)
        {
            return false;
        }

        this.IsOpen = false;
        this.Clear();
        return true;
    }

    private void Clear()
    {
        _providerUserId = string.Empty;
        _confirmation = string.Empty;
    }
}
