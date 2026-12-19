// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Role assignment dialog of the members page.</summary>
public sealed class MemberRoleAssignmentDialog
{
    private readonly MemberDialogGate _gate;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    public MemberRoleAssignmentDialog(MemberDialogGate gate) => _gate = gate;

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member whose roles dialog is open, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets the role slugs ticked in the roles dialog.</summary>
    public HashSet<string> Selected { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the localization key of the last roles dialog error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the roles dialog for <paramref name="member"/>. The server does not return current roles, so it starts empty.</summary>
    public void Open(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.Selected.Clear();
        this.ErrorKey = null;
        this.Target = member;
    }

    /// <summary>Closes the roles dialog.</summary>
    public void Close()
    {
        this.Target = null;
        this.Selected.Clear();
    }

    /// <summary>Replaces the target member's roles with the ticked ones.</summary>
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
        try
        {
            OpStatus status = await client
                .SetMemberRolesAsync(target.MemberId, [.. this.Selected.Select(RoleGrantWire.Permanent)], ct)
                .ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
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
            _gate.End();
        }
    }
}
