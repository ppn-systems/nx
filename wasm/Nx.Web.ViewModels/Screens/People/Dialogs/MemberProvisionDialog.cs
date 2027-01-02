// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>Provisioning dialog of the members page.</summary>
public sealed class MemberProvisionDialog
{
    private readonly MemberDialogGate _gate;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<CancellationToken, Task> _reload;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    /// <param name="members">Accessor of the live members client (changes after a reconnect).</param>
    /// <param name="reload">Reloads the member list after a successful provision.</param>
    public MemberProvisionDialog(MemberDialogGate gate, Func<IMemberSocketClient?> members, Func<CancellationToken, Task> reload)
    {
        _gate = gate;
        _members = members;
        _reload = reload;
    }

    /// <summary>Gets a value indicating whether the provisioning dialog is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the provisioning draft.</summary>
    public MemberProvisionDraft Draft { get; private set; } = new();

    /// <summary>Gets the localization key of the last provisioning error, or null.</summary>
    public string? ErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="ErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets the length the last refused password needed, or <c>0</c>.</summary>
    public int MinPasswordLength { get; private set; }

    /// <summary>Opens the provisioning dialog with a fresh draft (must-change default on).</summary>
    public void Open()
    {
        this.Draft = new MemberProvisionDraft();
        this.ErrorKey = null;
        this.IsOpen = true;
    }

    /// <summary>Closes the provisioning dialog and drops the draft (including the typed password).</summary>
    public void Close()
    {
        this.IsOpen = false;
        this.Draft = new MemberProvisionDraft();
    }

    /// <summary>Submits the provisioning dialog; on failure the dialog stays open with an error.</summary>
    public async Task<bool> SubmitAsync(CancellationToken ct = default)
    {
        if (!_gate.IsAvailable(_members))
        {
            return false;
        }

        this.ErrorKey = null;
        this.MinPasswordLength = 0;

        string email = this.Draft.Email.Trim();
        string displayName = this.Draft.DisplayName.Trim();
        bool mustChange = this.Draft.MustChangePassword;
        string password = this.Draft.InitialPassword;
        this.Draft.InitialPassword = string.Empty;
        MemberDialogOutcome outcome = await _gate
            .SendAsync(
                _members,
                async c =>
                {
                    (OpStatus status, _, int minPasswordLength) = await c.ProvisionMemberAsync(
                        email,
                        displayName,
                        password,
                        mustChange,
                        [.. this.Draft.RoleSlugs.Select(RoleGrantWire.Permanent)],
                        ct).ConfigureAwait(false);
                    this.MinPasswordLength = minPasswordLength;
                    return status;
                },
                ct: ct)
            .ConfigureAwait(false);
        this.ErrorKey = this.MinPasswordLength > 0 ? ScreenErrors.PasswordTooShort : outcome.ErrorKey;
        this.FieldInError = this.MinPasswordLength > 0 ? FormField.Password : FormField.None;
        if (!outcome.Succeeded)
        {
            return false;
        }

        this.Close();
        await _reload(ct).ConfigureAwait(false);
        return true;
    }
}
