// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>Edit (name and email) dialog of the members page.</summary>
public sealed class MemberEditDialog
{
    private readonly MemberDialogGate _gate;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Action<MemberRow, MemberRow> _replaceRow;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    /// <param name="members">Accessor of the live members client (changes after a reconnect).</param>
    /// <param name="replaceRow">Replaces a row of the member list.</param>
    public MemberEditDialog(MemberDialogGate gate, Func<IMemberSocketClient?> members, Action<MemberRow, MemberRow> replaceRow)
    {
        _gate = gate;
        _members = members;
        _replaceRow = replaceRow;
    }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member whose edit dialog is open, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets the edit draft.</summary>
    public MemberEditDraft Draft { get; private set; } = new();

    /// <summary>Gets the localization key of the last edit error, or null.</summary>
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

    /// <summary>Opens the edit dialog prefilled from <paramref name="member"/>.</summary>
    public void Open(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.Draft = new MemberEditDraft { DisplayName = member.DisplayName, Email = member.Email };
        this.ErrorKey = null;
        this.Target = member;
    }

    /// <summary>Closes the edit dialog.</summary>
    public void Close()
    {
        this.Target = null;
        this.Draft = new MemberEditDraft();
    }

    /// <summary>
    /// Sends only what was changed in the dialog, so that a list loaded earlier does not write an old value back; a duplicate
    /// email shows "Email đã được dùng".
    /// </summary>
    public async Task<bool> SubmitAsync(CancellationToken ct = default)
    {
        MemberRow? target = this.Target;
        if (target is null)
        {
            return false;
        }

        string name = this.Draft.DisplayName.Trim();
        string email = this.Draft.Email.Trim();

        // An empty field means "leave it" on the wire, so a field the administrator cleared is refused here.
        if ((name.Length == 0 && target.DisplayName.Length > 0) || (email.Length == 0 && target.Email.Length > 0))
        {
            this.ErrorKey = ScreenErrors.ForStatus(OpStatus.Invalid);
            return false;
        }

        string changedName = string.Equals(name, target.DisplayName, StringComparison.Ordinal) ? string.Empty : name;
        string changedEmail = string.Equals(email, target.Email, StringComparison.Ordinal) ? string.Empty : email;
        if (changedName.Length == 0 && changedEmail.Length == 0)
        {
            this.Close();
            return true;
        }

        if (!_gate.IsAvailable(_members))
        {
            return false;
        }

        this.ErrorKey = null;
        OpStatus? answered = null;
        MemberDialogOutcome outcome = await _gate
            .SendAsync(
                _members,
                async c =>
                {
                    OpStatus status = await c.UpdateMemberByAdminAsync(target.MemberId, changedName, changedEmail, ct).ConfigureAwait(false);
                    answered = status;
                    return status;
                },
                "MemberAdmin_Error_EmailInUse",
                ct)
            .ConfigureAwait(false);
        this.ErrorKey = outcome.ErrorKey;
        this.FieldInError = answered == OpStatus.Conflict ? FormField.Email : FormField.None;
        if (!outcome.Succeeded)
        {
            return false;
        }

        _replaceRow(target, target with { DisplayName = name, Email = email });
        this.Close();
        return true;
    }
}
