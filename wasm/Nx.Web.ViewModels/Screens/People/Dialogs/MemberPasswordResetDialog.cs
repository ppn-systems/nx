// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>Password reset dialog of the members page.</summary>
/// <param name="gate">Shared busy flag.</param>
/// <param name="members">Accessor of the live members client (changes after a reconnect).</param>
/// <param name="replaceRow">Replaces a row of the member list.</param>
public sealed class MemberPasswordResetDialog(MemberDialogGate gate, Func<IMemberSocketClient?> members, Action<MemberRow, MemberRow> replaceRow)
{

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member whose password reset dialog is open, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets or sets the new password typed in the reset dialog; cleared right after the request.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets the repeated new password; cleared right after the request.</summary>
    public string PasswordRepeat { get; set; } = string.Empty;

    /// <summary>Gets the localization key of the last reset error, or null.</summary>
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

    /// <summary>Opens the reset dialog with empty fields.</summary>
    public void Open(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.Password = string.Empty;
        this.PasswordRepeat = string.Empty;
        this.ErrorKey = null;
        this.Target = member;
    }

    /// <summary>Closes the reset dialog and drops the typed passwords.</summary>
    public void Close()
    {
        this.Target = null;
        this.Password = string.Empty;
        this.PasswordRepeat = string.Empty;
    }

    /// <summary>Sends the new password; both fields must match and are cleared after the call.</summary>
    public async Task<bool> SubmitAsync(CancellationToken ct = default)
    {
        MemberRow? target = this.Target;
        if (target is null)
        {
            return false;
        }

        if (!gate.IsAvailable(members))
        {
            return false;
        }

        this.ErrorKey = null;
        this.MinPasswordLength = 0;
        if (this.Password.Length == 0 || !string.Equals(this.Password, this.PasswordRepeat, StringComparison.Ordinal))
        {
            this.ErrorKey = "MemberAdmin_Error_Mismatch";
            this.FieldInError = FormField.Repeat;
            return false;
        }

        string password = this.Password;
        this.Password = string.Empty;
        this.PasswordRepeat = string.Empty;
        MemberDialogOutcome outcome = await gate
            .SendAsync(
                members,
                async c =>
                {
                    PasswordWriteSnapshot reply = await c.ResetMemberPasswordAsync(target.MemberId, password, ct).ConfigureAwait(false);
                    this.MinPasswordLength = reply.MinPasswordLength;
                    return reply.Status;
                },
                ct: ct)
            .ConfigureAwait(false);
        this.ErrorKey = this.MinPasswordLength > 0 ? ScreenErrors.PasswordTooShort : outcome.ErrorKey;
        this.FieldInError = this.MinPasswordLength > 0 ? FormField.Password : FormField.None;
        if (!outcome.Succeeded)
        {
            return false;
        }

        this.Target = null;
        replaceRow(target, target with { ActiveSessionCount = 0 });
        return true;
    }
}
