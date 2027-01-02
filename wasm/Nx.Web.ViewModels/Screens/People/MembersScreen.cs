// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Nx.Web.ViewModels.Screens.People.Dialogs;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>
/// The accounts behind the <c>/members</c> pages: permission predicates, the member dialogs, the bulk actions and the
/// import. The numbered list hands over the accounts of its page with <see cref="Show"/>; a member page loads its own.
/// </summary>
public sealed class MembersScreen
{
    private readonly LoadSequence _loads = new();
    private readonly Func<IMemberSocketClient?> _memberClient;
    private readonly Func<IRoleSocketClient?> _roles;
    private readonly Func<string, bool> _can;
    private readonly Func<Guid> _selfId;
    private readonly MemberDialogGate _gate;
    private const string OwnerSlug = "owner";
    private readonly AccountReader? _accounts;
    private readonly Guid _only;
    private IReadOnlyList<string> _selfRoles = [];
    private IReadOnlyList<MemberRow> _members = [];
    private readonly LoadSequence _counts = new();
    private int _activeOwnerCount;
    private MemberRow? _pinned;

    /// <summary>Initializes the screen.</summary>
    /// <param name="members">Accessor of the live member client (changes after a reconnect).</param>
    /// <param name="roles">Accessor of the live role client.</param>
    /// <param name="compliance">Accessor of the live compliance client.</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    /// <param name="selfId">Accessor of the signed-in member id; that member's own row has no lock, edit or reset action.</param>
    /// <param name="isOffline">Whether the session is reconnecting; a run over many accounts waits then.</param>
    /// <param name="delay">Waits between the requests of such a run.</param>
    /// <param name="time">Time source of the member search; defaults to the system clock.</param>
    /// <param name="people">
    /// Accessor of the live staff record client, which answers the list of people. With it the screen is the one behind the
    /// numbered list: it keeps what <see cref="Show"/> gives it and reads accounts by their id.
    /// </param>
    /// <param name="only">
    /// The one account behind a member page. With <paramref name="people"/> a caller of the administrative list is answered
    /// for this account alone, and the whole list is read only when the account is not there.
    /// </param>
    public MembersScreen(
        Func<IMemberSocketClient?> members,
        Func<IRoleSocketClient?> roles,
        Func<IComplianceSocketClient?> compliance,
        Func<string, bool> can,
        Func<Guid>? selfId = null,
        Func<bool>? isOffline = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        TimeProvider? time = null,
        Func<IStaffRecordSocketClient?>? people = null,
        Guid only = default)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(compliance);
        ArgumentNullException.ThrowIfNull(can);
        _memberClient = members;
        _roles = roles;
        _can = can;
        _selfId = selfId ?? (static () => Guid.Empty);
        _gate = new MemberDialogGate();
        this.Provision = new MemberProvisionDialog(_gate, members, this.LoadAsync);
        this.RoleAssignment = new MemberRoleAssignmentDialog(_gate, roles, this.ReloadMemberAsync, this.NeedsOwnerToSave);
        this.Lock = new MemberLockDialog(_gate, members, this.ReplaceRow);
        this.Edit = new MemberEditDialog(_gate, members, this.ReplaceRow);
        this.Reset = new MemberPasswordResetDialog(_gate, members, this.ReplaceRow);
        this.Export = new MemberExportDialog(_gate, compliance);
        this.Erase = new MemberEraseDialog(_gate, compliance);
        Func<bool> offline = isOffline ?? (static () => false);
        Func<TimeSpan, CancellationToken, Task> wait = delay ?? (static (time, ct) => Task.Delay(time, ct));
        _accounts = people is null ? null : new AccountReader(people, offline, wait);
        _only = only;
        this.Bulk = new MemberBulk(this, members, roles, can, new BulkRunner(offline, wait));
        this.Import = new AccountImport(this, members, can, new BulkRunner(offline, wait));
        this.Search = new MemberSearch(members, time, MemberSearchSnapshot.MaxPageSize);
        this.Search.Changed += this.OnSearchChanged;
    }

    /// <summary>Raised when a search changed the rows.</summary>
    public event Action? Changed;

    /// <summary>
    /// Gets the search behind the table of a member who may not read the administrative list; closed otherwise.
    /// </summary>
    public MemberSearch Search { get; }

    /// <summary>Gets the roles a member can be given (empty when the caller cannot read roles).</summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> Roles { get; private set; } = [];

    /// <summary>
    /// Gets a value indicating whether a role of the signed-in member allows staff records: true with a session that does
    /// not, when listing the roles brought a stored owner role up to date.
    /// </summary>
    public bool HasStaffRecordRole
        => this.OwnRoles().SelectMany(slug => RoleCompiler.Closure(slug, this.Roles))
            .Any(static r => r.Permissions.Contains(AdminPermissions.StaffRecordRead));

    /// <summary>
    /// Returns whether a role dialog offers <paramref name="role"/>: a role with a staff record node only to a standing
    /// owner, or when it is already held (hidden it would be sent along).
    /// </summary>
    public bool Offers(OrganizationRoleDefinitionWire role, IReadOnlyList<string> held)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(held);
        if (held.Contains(role.Slug, StringComparer.Ordinal))
        {
            return true;
        }

        RoleAuthority authority = this.Authority();
        return authority.IsStandingOwner || !authority.IsOwnerOnlyRole(role);
    }

    /// <summary>Returns whether only a standing owner can save <paramref name="ticked"/>, and the caller is none.</summary>
    public bool NeedsOwnerToSave(IEnumerable<string> ticked)
    {
        ArgumentNullException.ThrowIfNull(ticked);
        RoleAuthority authority = this.Authority();
        return !authority.IsStandingOwner
            && ticked.Any(slug => this.Roles.Any(r => r.Slug == slug && authority.IsOwnerOnlyRole(r)));
    }

    /// <summary>Returns whether the caller may change an account that holds <paramref name="held"/> at all.</summary>
    public bool CanActOnHolderOf(IReadOnlyList<string> held) => this.Authority().CanActOn(held);

    /// <summary>Gets a value indicating whether the rows carry status, roles and devices, and so the actions on them.</summary>
    public bool IsAdminList { get; private set; }

    /// <summary>Gets a value indicating whether a member list has arrived; before that, an absent member means nothing.</summary>
    public bool HasLoaded { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the "Thêm thành viên" button is shown.</summary>
    public bool CanProvision => _can(AdminPermissions.MemberCreate);

    /// <summary>
    /// Gets a value indicating whether the "Vai trò" button is shown. Only the administrative list carries the roles, and
    /// a change has to name the ones it was based on.
    /// </summary>
    public bool CanAssignRoles => this.IsAdminList && _can(AdminPermissions.RoleAssign);

    /// <summary>Gets a value indicating whether a dialog request is in flight (one request at a time across all dialogs).</summary>
    public bool IsBusy => _gate.IsBusy;

    /// <summary>Gets the provisioning dialog.</summary>
    public MemberProvisionDialog Provision { get; }

    /// <summary>Gets the role assignment dialog.</summary>
    public MemberRoleAssignmentDialog RoleAssignment { get; }

    /// <summary>Gets the lock / unlock confirmation dialog.</summary>
    public MemberLockDialog Lock { get; }

    /// <summary>Gets the edit dialog.</summary>
    public MemberEditDialog Edit { get; }

    /// <summary>Gets the password reset dialog.</summary>
    public MemberPasswordResetDialog Reset { get; }

    /// <summary>Gets the personal-data export dialog.</summary>
    public MemberExportDialog Export { get; }

    /// <summary>Gets the personal-data erasure dialog.</summary>
    public MemberEraseDialog Erase { get; }

    /// <summary>Gets the selection and the actions on many accounts.</summary>
    public MemberBulk Bulk { get; }

    /// <summary>Gets the accounts-from-a-file dialog.</summary>
    public AccountImport Import { get; }

    /// <summary>Gets the accounts here: those of the page shown, or the loaded list of a member page.</summary>
    public IReadOnlyList<MemberRow> Visible => _members;

    /// <summary>Gets a value indicating whether a dialog with typed input is open (defers silent updates).</summary>
    public bool HasOpenDialog => this.Provision.IsOpen
        || this.RoleAssignment.IsOpen
        || this.Lock.IsOpen
        || this.Edit.IsOpen
        || this.Reset.IsOpen
        || this.Export.IsOpen
        || this.Erase.IsOpen
        || this.Bulk.IsOpen
        || this.Import.IsOpen;

    /// <summary>Loads members and, when permitted, the role list.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IMemberSocketClient? client = _memberClient();
        IRoleSocketClient? roleClient = _roles();
        if (client is null || roleClient is null)
        {
            return;
        }

        if (_accounts is not null && _only == Guid.Empty)
        {
            await this.RefreshAsync(roleClient, ct).ConfigureAwait(false);
            return;
        }

        await _loads.RunAsync(
            static _ => { },
            k => this.ListErrorKey = k,
            async ticket =>
            {
                bool loaded = false;
                // The member a page asked for alone is read again, never carried over from an earlier load.
                _pinned = null;
                if (await this.LoadOnlyAsync(roleClient, ticket, ct).ConfigureAwait(false))
                {
                    return;
                }

                if (_can(AdminPermissions.MemberRead))
                {
                    // The administrative list also needs member.update or member.disable on the server;
                    // a missing permission falls back to the basic directory below.
                    try
                    {
                        (OpStatus adminStatus, IReadOnlyList<AdminMemberSnapshot> admins) = await client
                            .ListMembersForAdminAsync(ct).ConfigureAwait(false);
                        if (!_loads.IsCurrent(ticket))
                        {
                            return;
                        }

                        if (adminStatus == OpStatus.Ok)
                        {
                            this.IsAdminList = true;
                            this.Search.Close();
                            this.SetMembers([.. admins.Select(RowOf)]);
                            loaded = true;
                        }
                        else if (adminStatus != OpStatus.Forbidden)
                        {
                            this.ListErrorKey = ScreenErrors.ForStatus(adminStatus);
                            return;
                        }
                    }
                    catch (Exception ex) when (ScreenErrors.IsForbidden(ex))
                    {
                        if (!_loads.IsCurrent(ticket))
                        {
                            return;
                        }
                    }
                }

                if (!loaded)
                {
                    this.IsAdminList = false;
                    await this.Search.OpenAsync(string.Empty).ConfigureAwait(false);
                    if (!_loads.IsCurrent(ticket))
                    {
                        return;
                    }

                    this.ListErrorKey = this.Search.ErrorKey;
                }

                await this.LoadRolesAsync(roleClient, ticket, ct).ConfigureAwait(false);
            },
            ct).ConfigureAwait(false);
    }

    // Reads the one account of a member page. False leaves the load to the whole list: the caller has no administrative
    // list, or the account is not among the people, which is how one that was erased or is gone looks from here.
    private async Task<bool> LoadOnlyAsync(IRoleSocketClient roleClient, long ticket, CancellationToken ct)
    {
        if (_only == Guid.Empty || _accounts is null || !AdminRights.CanListAccounts(_can))
        {
            return false;
        }

        (string? error, IReadOnlyList<MemberRow> rows) = await this.ReadAsync([_only], ct).ConfigureAwait(false);
        if (!_loads.IsCurrent(ticket))
        {
            return true;
        }

        if (error is not null)
        {
            this.ListErrorKey = error;
            return true;
        }

        if (rows.Count == 0)
        {
            return false;
        }

        this.IsAdminList = true;
        this.SetMembers(rows);
        await this.LoadRolesAsync(roleClient, ticket, ct).ConfigureAwait(false);
        await this.CountOwnersAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Takes the accounts of the page of people shown; none for a caller without the administrative list.</summary>
    public void Show(IReadOnlyList<PersonRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        this.IsAdminList = AdminRights.CanListAccounts(_can);
        this.SetMembers(this.IsAdminList ? [.. rows.Select(static r => r.Account).OfType<AdminMemberSnapshot>().Select(RowOf)] : []);
    }

    internal static MemberRow RowOf(AdminMemberSnapshot account)
        => new(account.MemberId, account.DisplayName, account.Email, account.Status, account.RoleSlugs, account.LastSeenAtUnixMs, account.ActiveSessionCount)
        {
            RoleGrants = account.RoleGrants,
            MustChangePassword = account.MustChangePassword,
            CreatedAtUnixMs = account.CreatedAtUnixMs,
        };

    // The present rows of these accounts; one that is gone is left out.
    internal async Task<(string? ErrorKey, IReadOnlyList<MemberRow> Rows)> ReadAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (_accounts is null)
        {
            return (ScreenErrors.Network, []);
        }

        try
        {
            (OpStatus status, IReadOnlyList<MemberRow> rows) = await _accounts.ReadAsync([.. ids, _selfId()], ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                return (ScreenErrors.ForStatus(status), []);
            }

            this.KeepOwnRoles(rows);
            return (null, [.. rows.Where(r => ids.Contains(r.MemberId))]);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            return (ScreenErrors.ForException(ex), []);
        }
    }

    // Every address an account has, to compare a file with.
    internal async Task<(string? ErrorKey, IReadOnlyList<string> Emails)> ReadEmailsAsync(CancellationToken ct)
    {
        if (_accounts is null)
        {
            return (ScreenErrors.Network, []);
        }

        try
        {
            (OpStatus status, IReadOnlyList<string> emails) = await _accounts.ReadEmailsAsync(ct).ConfigureAwait(false);
            return status == OpStatus.Ok ? (null, emails) : (ScreenErrors.ForStatus(status), []);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            return (ScreenErrors.ForException(ex), []);
        }
    }

    // The roles, the caller's own, the count of owners, and the rows shown read again.
    private Task RefreshAsync(IRoleSocketClient roleClient, CancellationToken ct)
        => _loads.RunAsync(
            static _ => { },
            k => this.ListErrorKey = k,
            async ticket =>
            {
                await this.LoadRolesAsync(roleClient, ticket, ct).ConfigureAwait(false);
                bool administers = AdminRights.CanListAccounts(_can);
                if (!_loads.IsCurrent(ticket) || !administers)
                {
                    this.IsAdminList = this.IsAdminList && administers;
                    this.HasLoaded = _loads.IsCurrent(ticket) || this.HasLoaded;
                    return;
                }

                (string? error, IReadOnlyList<MemberRow> rows) = await this.ReadAsync([.. _members.Select(static m => m.MemberId), _selfId()], ct)
                    .ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (error is not null)
                {
                    this.ListErrorKey = error;
                    return;
                }

                this.IsAdminList = true;
                Guid self = _selfId();
                Dictionary<Guid, MemberRow> present = rows.ToDictionary(static r => r.MemberId);
                // A page may have turned meanwhile: a row not asked for stays as it was given.
                this.SetMembers([.. _members.Select(m => present.GetValueOrDefault(m.MemberId) ?? m)]);
                if (present.TryGetValue(self, out MemberRow? me))
                {
                    this.KeepOwnRoles([me]);
                }

                await this.CountOwnersAsync(ct).ConfigureAwait(false);
            },
            ct);

    /// <summary>Counts the active owners, on a load and again after an account changed; the latest count wins.</summary>
    public async Task CountOwnersAsync(CancellationToken ct = default)
    {
        if (_accounts is null || !_can(AdminPermissions.RoleRead)
            || this.Roles.FirstOrDefault(static r => r.Slug == OwnerSlug) is not { } owner)
        {
            return;
        }

        long ticket = _counts.Begin();
        // Unknown counts as the last one: the erase of an owner is then not offered.
        int owners = 0;
        try
        {
            (OpStatus status, int count) = await _accounts.CountActiveOwnersAsync(owner.RoleId, ct).ConfigureAwait(false);
            owners = status == OpStatus.Ok ? count : 0;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
        }

        if (_counts.IsCurrent(ticket))
        {
            _activeOwnerCount = owners;
        }
    }

    private async Task LoadRolesAsync(IRoleSocketClient roleClient, long ticket, CancellationToken ct)
    {
        if (!_can(AdminPermissions.RoleRead))
        {
            return;
        }

        try
        {
            (OpStatus status, OrganizationRoleDefinitionWire[] roles) = await roleClient.ListOrganizationRolesAsync(ct).ConfigureAwait(false);
            if (!_loads.IsCurrent(ticket))
            {
                return;
            }

            if (status == OpStatus.Ok)
            {
                this.Roles = roles;
            }
            else if (status != OpStatus.Forbidden)
            {
                this.ListErrorKey = ScreenErrors.ForStatus(status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsForbidden(ex))
        {
            // The member list stands; the role names stay as they were.
        }
    }

    private void KeepOwnRoles(IReadOnlyList<MemberRow> rows)
    {
        Guid self = _selfId();
        if (rows.FirstOrDefault(r => r.MemberId == self) is { } me)
        {
            _selfRoles = me.RoleSlugs;
        }
    }

    private IReadOnlyList<string> OwnRoles()
    {
        Guid self = _selfId();
        return _members.FirstOrDefault(m => m.MemberId == self)?.RoleSlugs ?? _selfRoles;
    }

    // The present row of one member; a list that could not be read again is not the present state.
    private async Task<(string? ErrorKey, MemberRow? Member)> ReloadMemberAsync(Guid memberId, CancellationToken ct)
    {
        await this.LoadAsync(ct).ConfigureAwait(false);
        return this.ListErrorKey is { } error ? (error, null)
            : this.Find(memberId) is { } member && this.IsAdminList ? (null, member)
            : ("Error_NotFound", null);
    }

    /// <summary>What the signed-in member can expect to be allowed, from the loaded roles and its own row.</summary>
    internal RoleAuthority Authority() => new(this.Roles, this.OwnRoles(), _can);

    /// <summary>Returns the loaded member <paramref name="memberId"/>, filtered out or not, or null.</summary>
    public MemberRow? Find(Guid memberId)
    {
        for (int i = 0; i < _members.Count; i++)
        {
            if (_members[i].MemberId == memberId)
            {
                return _members[i];
            }
        }

        return null;
    }

    /// <summary>Returns whether <paramref name="member"/> is the signed-in member.</summary>
    public bool IsSelf(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return member.MemberId == _selfId();
    }

    /// <summary>Returns whether the lock / unlock action is shown on <paramref name="member"/>.</summary>
    public bool CanLock(MemberRow member) => this.IsAdminList && _can(AdminPermissions.MemberDisable) && !this.IsSelf(member);

    /// <summary>Returns whether the edit and reset-password actions are shown on <paramref name="member"/>.</summary>
    public bool CanEdit(MemberRow member) => this.IsAdminList && _can(AdminPermissions.MemberUpdate) && !this.IsSelf(member);

    /// <summary>
    /// Returns whether the devices of <paramref name="member"/> are shown: the caller's own always, another member's only
    /// with the right the server asks for to list and end them.
    /// </summary>
    public bool CanSeeDevices(MemberRow member) => this.IsSelf(member) || _can(AdminPermissions.SessionRevokeAny);

    /// <summary>Returns whether the "Export data" action is shown on <paramref name="member"/>.</summary>
    public bool CanExport(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return this.IsAdminList && _can(AdminPermissions.ExportMember) && !member.IsErased;
    }

    /// <summary>Returns whether the "Erase personal data" action is shown (hidden for self, erased rows and the last owner).</summary>
    public bool CanErase(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return this.IsAdminList
            && _can(AdminPermissions.EraseMember)
            && !this.IsSelf(member)
            && !member.IsErased
            && !this.IsLastOwner(member);
    }

    private bool IsLastOwner(MemberRow member)
    {
        if (!member.RoleSlugs.Contains(OwnerSlug, StringComparer.Ordinal) || member.Status == MemberStatus.Disabled)
        {
            return false;
        }

        return _activeOwnerCount <= 1;
    }

    /// <summary>
    /// Makes sure the member of a member page is among the rows: a page of the directory may not reach them, so that one
    /// member is asked for alone.
    /// </summary>
    internal async Task IncludeAsync(Guid memberId, CancellationToken ct)
    {
        IMemberSocketClient? client = _memberClient();
        if (client is null || this.IsAdminList || !this.HasLoaded || !this.Search.HasMore || this.Find(memberId) is not null)
        {
            return;
        }

        try
        {
            (OpStatus status, MemberProfileSnapshot? profile) = await client.GetMemberProfileAsync(memberId, ct).ConfigureAwait(false);
            if (status == OpStatus.Ok && profile is not null && !string.IsNullOrWhiteSpace(profile.DisplayName))
            {
                // The profile says nothing about a locked account. The search returns active members only, so a member
                // it does not find stays "not found", as before.
                string text = string.IsNullOrWhiteSpace(profile.Email) ? profile.DisplayName : profile.Email;
                MemberSearchSnapshot found = await client
                    .SearchOrganizationMembersAsync(text, MemberSearchSnapshot.MaxPageSize, string.Empty, Guid.Empty, ct)
                    .ConfigureAwait(false);
                if (found.Status != OpStatus.Ok)
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(found.Status);
                    return;
                }

                if (!found.Members.Any(m => m.MemberId == memberId))
                {
                    return;
                }

                _pinned = new MemberRow(memberId, profile.DisplayName, profile.Email, null, [], 0, 0);
                this.SetMembers(_members);
            }
            else if (status is not (OpStatus.Ok or OpStatus.NotFound))
            {
                this.ListErrorKey = ScreenErrors.ForStatus(status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            this.ListErrorKey = ScreenErrors.ForException(ex);
        }
    }

    private void OnSearchChanged()
    {
        if (this.IsAdminList || !this.Search.IsOpen)
        {
            return;
        }

        // Before an answer the rows already shown stay.
        if (this.Search.HasAnswer)
        {
            this.ListErrorKey = this.Search.ErrorKey;
            this.SetMembers([.. this.Search.Results.Select(static m => new MemberRow(m.MemberId, m.DisplayName, m.Email, null, [], 0, 0))]);
        }

        this.Changed?.Invoke();
    }

    private void SetMembers(IReadOnlyList<MemberRow> rows)
    {
        if (!this.IsAdminList && _pinned is { } pinned && !rows.Any(r => r.MemberId == pinned.MemberId))
        {
            rows = [.. rows, pinned];
        }

        this.HasLoaded = true;
        _members = rows;

        // The numbered list holds one page: its count of owners is the server's.
        if (_accounts is null)
        {
            _activeOwnerCount = rows.Count(static r => r.Status != MemberStatus.Disabled && r.RoleSlugs.Contains(OwnerSlug, StringComparer.Ordinal));
        }
    }

    private void ReplaceRow(MemberRow old, MemberRow replacement)
    {
        List<MemberRow> rows = [.. _members];
        int index = rows.FindIndex(r => r.MemberId == old.MemberId);
        if (index >= 0)
        {
            rows[index] = replacement;
            this.SetMembers(rows);
        }
    }
}
