// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Edit (name and email) dialog of the members page.</summary>
public sealed class MemberEditDialog
{
    private readonly MemberDialogGate _gate;
    private readonly Action<MemberRow, MemberRow> _replaceRow;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    /// <param name="replaceRow">Replaces a row of the member list.</param>
    public MemberEditDialog(MemberDialogGate gate, Action<MemberRow, MemberRow> replaceRow)
    {
        _gate = gate;
        _replaceRow = replaceRow;
    }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member whose edit dialog is open, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets the edit draft.</summary>
    public MemberEditDraft Draft { get; private set; } = new();

    /// <summary>Gets the localization key of the last edit error, or null.</summary>
    public string? ErrorKey { get; private set; }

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

    /// <summary>Saves name and email; a duplicate email shows "Email đã được dùng".</summary>
    public async Task<bool> SubmitAsync(CancellationToken ct = default)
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

        this.ErrorKey = null;
        string name = this.Draft.DisplayName.Trim();
        string email = this.Draft.Email.Trim();
        try
        {
            OpStatus status = await client.UpdateMemberByAdminAsync(target.MemberId, name, email, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ErrorKey = status == OpStatus.Conflict ? "MemberAdmin_Error_EmailInUse" : ScreenErrors.ForStatus(status);
                return false;
            }

            _replaceRow(target, target with { DisplayName = name, Email = email });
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
            _gate.End();
        }
    }
}
