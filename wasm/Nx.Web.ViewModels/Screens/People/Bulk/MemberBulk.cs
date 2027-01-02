// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.People.Bulk;

/// <summary>What is done to every selected account.</summary>
public enum BulkAction
{
    /// <summary>Lock the accounts.</summary>
    Lock,

    /// <summary>Unlock the accounts.</summary>
    Unlock,

    /// <summary>Give one more role.</summary>
    AddRole,

    /// <summary>Take one role away.</summary>
    RemoveRole,
}

/// <summary>The selection of the members page and the action on all of it: confirm, run, result.</summary>
public sealed class MemberBulk
{
    /// <summary>Locking more accounts than this asks for their number.</summary>
    public const int TypedCountAbove = 50;

    private readonly MembersScreen _screen;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<IRoleSocketClient?> _roles;
    private readonly Func<string, bool> _can;
    // The ticked rows are kept here: another page, size or order does not drop them.
    private readonly Dictionary<Guid, MemberRow> _selected = [];
    private readonly Dictionary<Guid, (RoleGrantWire[] Grants, RoleGrantWire[] BasedOn)> _newRoles = [];
    private CancellationTokenSource? _abort;

    internal MemberBulk(
        MembersScreen screen,
        Func<IMemberSocketClient?> members,
        Func<IRoleSocketClient?> roles,
        Func<string, bool> can,
        BulkRunner runner)
    {
        _screen = screen;
        _members = members;
        _roles = roles;
        _can = can;
        this.Runner = runner;
    }

    /// <summary>Gets the runner of the confirmed action.</summary>
    public BulkRunner Runner { get; }

    /// <summary>Gets a value indicating whether the caller can lock and unlock accounts.</summary>
    public bool CanLock => _screen.IsAdminList && _can(AdminPermissions.MemberDisable);

    /// <summary>Gets a value indicating whether the caller can change the roles of accounts.</summary>
    public bool CanChangeRoles => _screen.IsAdminList && _can(AdminPermissions.RoleAssign) && this.GivableRoles.Count > 0;

    /// <summary>Gets a value indicating whether rows have a selection box.</summary>
    public bool CanSelect => this.CanLock || this.CanChangeRoles;

    /// <summary>Gets the roles the caller can give or take.</summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> GivableRoles
    {
        get
        {
            RoleAuthority authority = _screen.Authority();
            return [.. _screen.Roles.Where(r => authority.CanGive([r.Slug]))];
        }
    }

    /// <summary>Gets the selected accounts, those of other pages included.</summary>
    public IReadOnlyList<MemberRow> Selected => [.. _selected.Values.Select(m => _screen.Find(m.MemberId) ?? m)];

    /// <summary>Gets the number of selected accounts the page shown does not have.</summary>
    public int HiddenCount => _selected.Count - _screen.Visible.Count(m => _selected.ContainsKey(m.MemberId));

    /// <summary>Gets the number of rows of the page that can be selected.</summary>
    public int SelectableCount => this.Selectable().Count();

    /// <summary>Gets a value indicating whether every selectable row of the page is selected.</summary>
    public bool AllVisibleSelected => this.Selectable().Any() && this.Selectable().All(m => _selected.ContainsKey(m.MemberId));

    /// <summary>Gets a value indicating whether some, but not every, selectable row of the page is selected.</summary>
    public bool SomeVisibleSelected => !this.AllVisibleSelected && this.Selectable().Any(m => _selected.ContainsKey(m.MemberId));

    /// <summary>Gets why the rows of the filter that cannot be selected cannot, with how many each.</summary>
    public IReadOnlyList<(string ReasonKey, int Count)> Blocked
        => [.. _screen.Visible.Select(this.BlockReason).OfType<string>().GroupBy(static k => k).Select(static g => (g.Key, g.Count()))];

    /// <summary>Gets the action of the open dialog, or null.</summary>
    public BulkAction? Action { get; private set; }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Action is not null;

    /// <summary>Gets a value indicating whether the list is read again before the first request.</summary>
    public bool IsPreparing { get; private set; }

    /// <summary>Gets the items of the finished or running action.</summary>
    public IReadOnlyList<BulkItem> Items { get; private set; } = [];

    /// <summary>Gets a value indicating whether the run has ended and the result is shown.</summary>
    public bool HasResult => this.Items.Count > 0 && !this.Runner.IsRunning;

    /// <summary>Gets the role chosen in an add or remove dialog. It is empty until the caller chooses one.</summary>
    public string RoleSlug { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether the open action still needs a role the caller can give.</summary>
    public bool NeedsRole => this.Action is BulkAction.AddRole or BulkAction.RemoveRole && !this.IsGivable(this.RoleSlug);

    /// <summary>Gets a value indicating whether the number of accounts has to be typed before the run.</summary>
    public bool NeedsTypedCount => this.Action == BulkAction.Lock && this.Targets.Count > TypedCountAbove;

    /// <summary>Gets or sets what is typed as the number of accounts.</summary>
    public string TypedCount { get; set; } = string.Empty;

    /// <summary>Gets the localization key of why the typed number does not pass, or null.</summary>
    public string? CountErrorKey { get; private set; }

    /// <summary>Gets the localization key of why the run could not start, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the accounts the open action would change.</summary>
    public IReadOnlyList<MemberRow> Targets => [.. this.Selected.Where(m => this.SkipReason(m) is null)];

    /// <summary>Gets the selected accounts the open action leaves alone, each with why.</summary>
    public IReadOnlyList<(MemberRow Member, string ReasonKey)> Skipped
        => [.. this.Selected.Select(m => (Member: m, ReasonKey: this.SkipReason(m))).Where(static p => p.ReasonKey is not null).Select(static p => (p.Member, p.ReasonKey!))];

    /// <summary>Returns the localization key of why <paramref name="member"/> cannot be selected, or null.</summary>
    public string? BlockReason(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return _screen.IsSelf(member) ? "Bulk_Block_Self"
            : member.IsErased ? "Bulk_Block_Erased"
            : !_screen.Authority().CanActOn(member.RoleSlugs) ? "Bulk_Block_Authority"
            : null;
    }

    /// <summary>Returns whether <paramref name="memberId"/> is selected.</summary>
    public bool IsSelected(Guid memberId) => _selected.ContainsKey(memberId);

    /// <summary>Selects or unselects one row.</summary>
    public void Set(MemberRow member, bool selected)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.EverybodyResult = null;
        this.EverybodyFailed = false;
        if (selected && this.BlockReason(member) is null)
        {
            _selected[member.MemberId] = member;
        }
        else
        {
            _ = _selected.Remove(member.MemberId);
        }
    }

    /// <summary>Gets what choosing everybody who matches ended with, or null when that was not done.</summary>
    public (int Chosen, IReadOnlyList<(string ReasonKey, int Count)> LeftOut)? EverybodyResult { get; private set; }

    /// <summary>Gets a value indicating whether choosing everybody who matches could not be done.</summary>
    public bool EverybodyFailed { get; private set; }

    /// <summary>
    /// Chooses everybody in <paramref name="people"/> who can be chosen, and counts the rest by why not. Null, a list that
    /// could not be read, chooses nobody.
    /// </summary>
    public void SelectEverybody(IReadOnlyList<PersonRow>? people)
    {
        this.Clear();
        if (people is null)
        {
            this.EverybodyFailed = true;
            return;
        }

        List<string> reasons = [];
        foreach (PersonRow person in people)
        {
            if (person.Account is not { } account)
            {
                reasons.Add("People_NoSignIn");
                continue;
            }

            MemberRow member = MembersScreen.RowOf(account);
            if (this.BlockReason(member) is { } reason)
            {
                reasons.Add(reason);
            }
            else
            {
                _selected[member.MemberId] = member;
            }
        }

        this.EverybodyResult = (_selected.Count, [.. reasons.GroupBy(static r => r).Select(static g => (g.Key, g.Count()))]);
    }

    /// <summary>Selects, or unselects, every row of the page.</summary>
    public void SetAllVisible(bool selected)
    {
        foreach (MemberRow member in this.Selectable().ToArray())
        {
            this.Set(member, selected);
        }
    }

    /// <summary>Unselects everything.</summary>
    public void Clear()
    {
        _selected.Clear();
        this.EverybodyResult = null;
        this.EverybodyFailed = false;
    }

    /// <summary>Opens the confirmation of <paramref name="action"/>.</summary>
    public void Open(BulkAction action)
    {
        if (this.Runner.IsRunning || _selected.Count == 0)
        {
            return;
        }

        this.ErrorKey = null;
        this.Items = [];
        // Never chosen ahead: the first role one may give can be the owner's.
        this.RoleSlug = string.Empty;
        this.TypedCount = string.Empty;
        this.CountErrorKey = null;
        this.Action = action;
    }

    /// <summary>Closes the dialog; does nothing while requests are being sent.</summary>
    public void Close()
    {
        if (!this.Runner.IsRunning && !this.IsPreparing)
        {
            this.Action = null;
            this.Items = [];
        }
    }

    /// <summary>Ends a run because the page is left.</summary>
    public void Abort() => _abort?.Cancel();

    /// <summary>Reads the list again, so roles are not replaced from an old copy, then sends one request per account.</summary>
    public async Task ConfirmAsync(CancellationToken ct = default)
    {
        if (this.Action is not { } action || this.Runner.IsRunning || this.IsPreparing || this.Items.Count > 0
            || (action is BulkAction.AddRole or BulkAction.RemoveRole && this.RoleSlug.Length == 0))
        {
            return;
        }

        if (this.NeedsTypedCount && this.TypedCount.Trim() != this.Targets.Count.ToString(CultureInfo.InvariantCulture))
        {
            this.CountErrorKey = "Bulk_Error_Count";
            return;
        }

        this.CountErrorKey = null;

        // What the dialog showed: nothing outside this set is ever changed.
        HashSet<Guid> confirmed = [.. this.Targets.Select(static t => t.MemberId)];
        string? error;
        using CancellationTokenSource abort = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _abort = abort;
        this.ErrorKey = null;
        this.IsPreparing = true;
        try
        {
            await _screen.LoadAsync(abort.Token).ConfigureAwait(false);
            error = _screen.ListErrorKey ?? await this.ReadSelectedAsync(abort.Token).ConfigureAwait(false);
        }
        finally
        {
            this.IsPreparing = false;
        }

        if (error is not null || !_screen.IsAdminList)
        {
            this.ErrorKey = error ?? "Error_Forbidden";
            _abort = null;
            return;
        }

        bool roleGone = this.NeedsRole;
        if (roleGone)
        {
            this.RoleSlug = string.Empty;
        }

        IReadOnlyList<MemberRow> targets = this.Targets;
        if (roleGone || !confirmed.SetEquals(targets.Select(static t => t.MemberId)))
        {
            // Ask again, with the new number.
            this.ErrorKey = "Bulk_Changed";
            this.TypedCount = string.Empty;
            _abort = null;
            return;
        }

        if (targets.Count == 0)
        {
            _abort = null;
            return;
        }

        _newRoles.Clear();

        this.Items = [.. targets.Select(static m => new BulkItem { MemberId = m.MemberId, Name = m.DisplayName, Email = m.Email })];
        if (action is BulkAction.Lock or BulkAction.Unlock)
        {
            bool disable = action == BulkAction.Lock;
            await this.Runner.RunAsync(
                this.Items,
                _members,
                (client, item, token) => client.SetMemberDisabledAsync(item.MemberId, disable, token),
                () => _can(AdminPermissions.MemberDisable),
                RefusalKey,
                ct: abort.Token).ConfigureAwait(false);
        }
        else
        {
            await this.Runner.RunAsync(
                this.Items,
                _roles,
                (client, item, token) => client.SetMemberRolesAsync(item.MemberId, _newRoles[item.MemberId].Grants, _newRoles[item.MemberId].BasedOn, token),
                () => _can(AdminPermissions.RoleAssign),
                RefusalKey,
                this.PrepareRolesAsync,
                abort.Token).ConfigureAwait(false);
        }

        _abort = null;
        if (!abort.IsCancellationRequested)
        {
            this.Clear();
            await _screen.LoadAsync(ct).ConfigureAwait(false);
        }
    }

    // Read again by their ids: a role or a lock may have changed since a row was ticked, on a page not shown any more.
    private async Task<string?> ReadSelectedAsync(CancellationToken ct)
    {
        (string? error, IReadOnlyList<MemberRow> rows) = await _screen.ReadAsync([.. _selected.Keys], ct).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        Dictionary<Guid, MemberRow> present = rows.ToDictionary(static r => r.MemberId);
        foreach (Guid id in _selected.Keys.ToArray())
        {
            this.Keep(id, present.GetValueOrDefault(id));
        }

        return null;
    }

    private void Keep(Guid memberId, MemberRow? present)
    {
        if (present is null)
        {
            _ = _selected.Remove(memberId);
        }
        else
        {
            _selected[memberId] = present;
        }
    }

    private bool IsGivable(string slug) => this.GivableRoles.Any(r => string.Equals(r.Slug, slug, StringComparison.Ordinal));

    // The request replaces the whole role set, so it is built from the newest list there is and names what it was built
    // from: the server refuses it when another administrator has changed the roles since.
    private async Task<(OpStatus Status, string? SkipKey)> PrepareRolesAsync(BulkItem item, bool stale, CancellationToken ct)
    {
        // Every chosen row, not this one alone: the ones after it were built from the same old reading.
        if (stale && (await this.ReadSelectedAsync(ct).ConfigureAwait(false) is not null || !_screen.IsAdminList))
        {
            return (OpStatus.Unavailable, null);
        }

        if (!_selected.TryGetValue(item.MemberId, out MemberRow? member))
        {
            return (OpStatus.Ok, "Bulk_Skip_Gone");
        }

        string slug = this.RoleSlug;
        string? skip = this.IsGivable(slug) ? this.SkipReason(member) : "Bulk_Skip_RoleNotGivable";
        _newRoles[item.MemberId] = (
            this.Action == BulkAction.RemoveRole
                ? [.. member.RoleGrants.Where(g => !string.Equals(g.Slug, slug, StringComparison.Ordinal))]
                : [.. member.RoleGrants, RoleGrantWire.Permanent(slug)],
            [.. member.RoleGrants]);
        return (OpStatus.Ok, skip);
    }

    private static string RefusalKey(OpStatus status)
        => status == OpStatus.Forbidden ? "Bulk_Reason_Forbidden"
            : status == OpStatus.Conflict ? "Bulk_Reason_Conflict"
            : status == OpStatus.Stale ? "Bulk_Reason_Changed"
            : ScreenErrors.ForStatus(status);

    private bool KeepsOwnerOnlyRole(MemberRow member)
    {
        RoleAuthority authority = _screen.Authority();
        return !authority.IsStandingOwner
            && _screen.Roles.Any(r => member.RoleSlugs.Contains(r.Slug, StringComparer.Ordinal)
                && !(this.Action == BulkAction.RemoveRole && r.Slug == this.RoleSlug)
                && authority.IsOwnerOnlyRole(r));
    }

    private IEnumerable<MemberRow> Selectable() => _screen.Visible.Where(m => this.BlockReason(m) is null);

    private string? SkipReason(MemberRow member)
        => this.BlockReason(member) ?? this.Action switch
        {
            // The request names what it was built from, and that list has a wire bound.
            BulkAction.AddRole or BulkAction.RemoveRole when member.RoleGrants.Count > SetMemberRoles.MaxBaseGrants => "Bulk_Skip_TooManyRoles",
            // A role the account keeps counts as given, and one of these only an owner gives.
            BulkAction.AddRole or BulkAction.RemoveRole when this.KeepsOwnerOnlyRole(member) => "Bulk_Skip_OwnerOnly",
            BulkAction.Lock => member.Status == MemberStatus.Disabled ? "Bulk_Skip_Locked" : null,
            BulkAction.Unlock => member.Status == MemberStatus.Disabled ? null : "Bulk_Skip_NotLocked",
            BulkAction.AddRole => this.RoleSlug.Length == 0 ? "Bulk_Skip_NoRoleChosen"
                : member.RoleSlugs.Contains(this.RoleSlug, StringComparer.Ordinal) ? "Bulk_Skip_HasRole"
                : member.RoleSlugs.Count >= ProvisionMember.MaxRoleGrants ? "Bulk_Skip_TooManyRoles"
                : null,
            BulkAction.RemoveRole => !member.RoleSlugs.Contains(this.RoleSlug, StringComparer.Ordinal) ? "Bulk_Skip_LacksRole"
                : member.RoleSlugs.Count == 1 ? "Bulk_Skip_OnlyRole"
                : null,
            _ => null,
        };
}
