// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Password reset dialog of the members page.</summary>
/// <param name="gate">Shared busy flag.</param>
/// <param name="replaceRow">Replaces a row of the member list.</param>
public sealed class MemberPasswordResetDialog(MemberDialogGate gate, Action<MemberRow, MemberRow> replaceRow)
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
    public string? ErrorKey { get; private set; }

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

        IIdentitySocketClient? client = gate.TryBegin();
        if (client is null)
        {
            return false;
        }

        this.ErrorKey = null;
        if (this.Password.Length == 0 || !string.Equals(this.Password, this.PasswordRepeat, StringComparison.Ordinal))
        {
            this.ErrorKey = "MemberAdmin_Error_Mismatch";
            gate.End();
            return false;
        }

        string password = this.Password;
        this.Password = string.Empty;
        this.PasswordRepeat = string.Empty;
        try
        {
            OpStatus status = await client.ResetMemberPasswordAsync(target.MemberId, password, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            this.Target = null;
            replaceRow(target, target with { ActiveSessionCount = 0 });
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            gate.End();
        }
    }
}
