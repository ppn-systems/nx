// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Role assignment dialog of the members page.</summary>
public sealed class MemberRoleAssignmentDialog
{
    private readonly MemberDialogGate _gate;
    private readonly Func<IRoleSocketClient?> _roles;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    /// <param name="roles">Accessor of the live roles client (changes after a reconnect).</param>
    public MemberRoleAssignmentDialog(MemberDialogGate gate, Func<IRoleSocketClient?> roles)
    {
        _gate = gate;
        _roles = roles;
    }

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

        if (!_gate.IsAvailable(_roles))
        {
            return false;
        }

        this.ErrorKey = null;
        MemberDialogOutcome outcome = await _gate
            .SendAsync(_roles, c => c.SetMemberRolesAsync(target.MemberId, [.. this.Selected.Select(RoleGrantWire.Permanent)], ct), ct: ct)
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
