// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>Role assignment dialog of the members page.</summary>
public sealed class MemberRoleAssignmentDialog
{
    private readonly MemberDialogGate _gate;
    private readonly Func<IRoleSocketClient?> _roles;
    private readonly Func<Guid, CancellationToken, Task<(string? ErrorKey, MemberRow? Member)>> _reload;
    private readonly Func<IEnumerable<string>, bool> _needsOwner;
    private RoleGrantWire[] _basedOn = [];

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    /// <param name="roles">Accessor of the live roles client (changes after a reconnect).</param>
    /// <param name="reload">Reads the list again and returns the present row, or why it could not.</param>
    /// <param name="needsOwner">Whether only an owner can save the ticked roles, and the caller is none.</param>
    public MemberRoleAssignmentDialog(
        MemberDialogGate gate,
        Func<IRoleSocketClient?> roles,
        Func<Guid, CancellationToken, Task<(string? ErrorKey, MemberRow? Member)>> reload,
        Func<IEnumerable<string>, bool>? needsOwner = null)
    {
        _needsOwner = needsOwner ?? (static _ => false);
        _gate = gate;
        _roles = roles;
        _reload = reload;
    }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member whose roles dialog is open, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets the role slugs ticked in the roles dialog.</summary>
    public HashSet<string> Selected { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the localization key of the last roles dialog error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the last save was refused because the member's roles had changed: the dialog then
    /// offers to load the present ones.
    /// </summary>
    public bool IsStale { get; private set; }

    /// <summary>Returns until when the member holds the role, in Unix milliseconds, or 0 for no end.</summary>
    public long ExpiresAtUnixMs(string slug)
        => Array.Find(_basedOn, g => string.Equals(g.Slug, slug, StringComparison.Ordinal))?.ExpiresAtUnixMs ?? 0;

    /// <summary>Opens the roles dialog on the roles <paramref name="member"/> holds.</summary>
    public void Open(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.Selected.Clear();
        this.Selected.UnionWith(member.RoleSlugs);
        _basedOn = [.. member.RoleGrants];
        this.ErrorKey = null;
        this.IsStale = false;
        this.Target = member;
    }

    /// <summary>Replaces what is ticked with the roles the member holds now; nothing is sent.</summary>
    public async Task LoadPresentAsync(CancellationToken ct = default)
    {
        if (this.Target is not { } target || _gate.IsBusy)
        {
            return;
        }

        (string? errorKey, MemberRow? member) = await _reload(target.MemberId, ct).ConfigureAwait(false);
        if (!ReferenceEquals(this.Target, target))
        {
            return;
        }

        if (member is null)
        {
            this.ErrorKey = errorKey;
            return;
        }

        this.Open(member);
    }

    /// <summary>Closes the roles dialog.</summary>
    public void Close()
    {
        this.Target = null;
        this.IsStale = false;
        _basedOn = [];
        this.Selected.Clear();
    }

    /// <summary>Replaces the target member's roles with the ticked ones.</summary>
    public async Task<bool> SubmitAsync(CancellationToken ct = default)
    {
        MemberRow? target = this.Target;
        if (target is null || _needsOwner(this.Selected))
        {
            return false;
        }

        if (!_gate.IsAvailable(_roles))
        {
            return false;
        }

        this.ErrorKey = null;
        if (_basedOn.Length > SetMemberRoles.MaxBaseGrants)
        {
            this.ErrorKey = "Error_Invalid";
            return false;
        }

        // A role that stays keeps its end date.
        RoleGrantWire[] grants =
        [
            .. this.Selected.Select(slug => new RoleGrantWire { Slug = slug, ExpiresAtUnixMs = this.ExpiresAtUnixMs(slug) }),
        ];
        OpStatus? answer = null;
        MemberDialogOutcome outcome = await _gate
            .SendAsync(
                _roles,
                async c => (answer = await c.SetMemberRolesAsync(target.MemberId, grants, _basedOn, ct).ConfigureAwait(false)).Value,
                ct: ct)
            .ConfigureAwait(false);
        this.IsStale = answer == OpStatus.Stale;
        this.ErrorKey = answer == OpStatus.Stale ? "MemberRoles_Error_Changed"
            : answer == OpStatus.Conflict ? "MemberRoles_Error_LastOwner"
            : outcome.ErrorKey;
        if (!outcome.Succeeded)
        {
            return false;
        }

        this.Close();

        // The next dialog on this member is built from the row, so the row has to be the present one.
        _ = await _reload(target.MemberId, ct).ConfigureAwait(false);
        return true;
    }
}
