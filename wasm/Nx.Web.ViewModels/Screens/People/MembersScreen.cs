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
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Nx.Web.ViewModels.Screens.People.Dialogs;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>
/// State of the <c>/members</c> page: directory with accent-insensitive filter, permission predicates and the member dialogs.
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
    private const int RowStep = 100;
    private static readonly TimeSpan s_typingPause = TimeSpan.FromMilliseconds(150);
    private readonly TimeProvider _time;
    private CancellationTokenSource? _typing;
    private int _rows = RowStep;
    private AccountCheck _check;
    private IReadOnlyList<MemberRow> _members = [];
    private string[] _foldedNames = [];
    private string[] _foldedEmails = [];
    private int _activeOwnerCount;
    private string _query = string.Empty;
    private MemberStatus? _statusFilter;
    private MemberRow? _pinned;

    /// <summary>Initializes the screen.</summary>
    /// <param name="members">Accessor of the live member client (changes after a reconnect).</param>
    /// <param name="roles">Accessor of the live role client.</param>
    /// <param name="compliance">Accessor of the live compliance client.</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    /// <param name="selfId">Accessor of the signed-in member id; that member's own row has no lock, edit or reset action.</param>
    /// <param name="isOffline">Whether the session is reconnecting; a run over many accounts waits then.</param>
    /// <param name="delay">Waits between the requests of such a run.</param>
    /// <param name="time">Time source of the typing pause and of the age limits of <see cref="Check"/>; defaults to the system clock.</param>
    public MembersScreen(
        Func<IMemberSocketClient?> members,
        Func<IRoleSocketClient?> roles,
        Func<IComplianceSocketClient?> compliance,
        Func<string, bool> can,
        Func<Guid>? selfId = null,
        Func<bool>? isOffline = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(compliance);
        ArgumentNullException.ThrowIfNull(can);
        _memberClient = members;
        _roles = roles;
        _can = can;
        _time = time ?? TimeProvider.System;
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
        this.Bulk = new MemberBulk(this, members, roles, can, new BulkRunner(offline, wait));
        this.Import = new AccountImport(this, members, can, new BulkRunner(offline, wait));
        this.Search = new MemberSearch(members, time, MemberSearchSnapshot.MaxPageSize);
        this.Search.Changed += this.OnSearchChanged;
    }

    /// <summary>Raised when a search or a pause in typing changed what the table shows.</summary>
    public event Action? Changed;

    /// <summary>
    /// Gets the search behind the table of a member who may not read the administrative list; closed otherwise.
    /// </summary>
    public MemberSearch Search { get; }

    /// <summary>Gets the roles a member can be given (empty when the caller cannot read roles).</summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> Roles { get; private set; } = [];

    /// <summary>Gets the filtered members.</summary>
    public IReadOnlyList<MemberRow> Visible { get; private set; } = [];

    /// <summary>Gets the rows of <see cref="Visible"/> the table draws: a step of them, and a step more on each request.</summary>
    public IEnumerable<MemberRow> Drawn => this.Visible.Take(_rows);

    /// <summary>Gets a value indicating whether the filter keeps rows the table does not draw yet.</summary>
    public bool HasUndrawnRows => this.Visible.Skip(_rows).Any();

    /// <summary>Draws one more step of rows.</summary>
    public void DrawMore() => _rows += RowStep;

    /// <summary>Gets or sets the filter text; accents and case are ignored.</summary>
    public string Query
    {
        get => _query;
        set
        {
            this.StopTyping();
            _query = value ?? string.Empty;
            _rows = RowStep;
            if (this.IsAdminList || !this.Search.IsOpen)
            {
                this.ApplyFilter();
                return;
            }

            // The rows here are one page of the organization: only the server can say who else matches.
            this.Search.SetQuery(_query);
        }
    }

    /// <summary>
    /// Takes the text of the filter box. The rows loaded here are filtered once typing pauses; a list the server searches
    /// has its own pause.
    /// </summary>
    public async Task SetFilterAsync(string text)
    {
        if (!this.IsAdminList)
        {
            this.Query = text;
            return;
        }

        this.StopTyping();
        using CancellationTokenSource typing = new();
        _typing = typing;
        try
        {
            await Task.Delay(s_typingPause, _time, typing.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (typing.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            if (_typing == typing)
            {
                _typing = null;
            }
        }

        this.Query = text;
        this.Changed?.Invoke();
    }

    private void StopTyping() => _typing?.Cancel();

    /// <summary>Gets or sets the status filter (null shows every status; only meaningful on the administrative list).</summary>
    public MemberStatus? StatusFilter
    {
        get => _statusFilter;
        set
        {
            _statusFilter = value;
            _rows = RowStep;
            this.ApplyFilter();
        }
    }

    /// <summary>Gets or sets a further filter of the administrative list, or null.</summary>
    public Func<MemberRow, bool>? RowFilter { get; set; }

    /// <summary>Applies the filters again, after what <see cref="RowFilter"/> reads changed.</summary>
    public void Refilter() => this.ApplyFilter();

    /// <summary>
    /// Gets a value indicating whether a role of the signed-in member allows staff records: true with a session that does
    /// not, when listing the roles brought a stored owner role up to date.
    /// </summary>
    public bool HasStaffRecordRole
    {
        get
        {
            Guid self = _selfId();
            IReadOnlyList<string> own = _members.FirstOrDefault(m => m.MemberId == self)?.RoleSlugs ?? [];
            return own.SelectMany(slug => RoleCompiler.Closure(slug, this.Roles))
                .Any(static r => r.Permissions.Contains(AdminPermissions.StaffRecordRead));
        }
    }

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

    /// <summary>
    /// Gets or sets which accounts need a look (only meaningful on the administrative list). The rows are filtered by
    /// <see cref="AppliedCheck"/>.
    /// </summary>
    public AccountCheck Check
    {
        get => _check;
        set
        {
            _check = value;
            _rows = RowStep;
            this.ApplyFilter();
        }
    }

    /// <summary>Gets the choice the table follows: <see cref="Check"/>, unless this page cannot answer it.</summary>
    public AccountCheck AppliedCheck
        => !this.IsAdminList || (_check == AccountCheck.Elevated && !this.CanCheckElevated) ? AccountCheck.All : _check;

    /// <summary>Gets a value indicating whether the roles are known, which tells which accounts are elevated.</summary>
    public bool CanCheckElevated => _can(AdminPermissions.RoleRead) && this.Roles is { Count: > 0 };

    /// <summary>Gets the text of an empty table: a search that found nobody is not an organization without members.</summary>
    public string EmptyKey => this.Query.Trim().Length > 0 || this.RowFilter is not null || this.StatusFilter is not null || this.AppliedCheck != AccountCheck.All ? "Members_NoMatch" : "Members_Empty";

    /// <summary>Gets a value indicating whether the table has the status, roles, last seen and devices columns.</summary>
    public bool IsAdminList { get; private set; }

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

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

    /// <summary>Gets every loaded member, filtered or not.</summary>
    internal IReadOnlyList<MemberRow> Members => _members;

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

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                bool loaded = false;
                // The member a page asked for alone is read again, never carried over from an earlier load.
                _pinned = null;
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
                            this.SetMembers([.. admins.Select(static m => new MemberRow(m.MemberId, m.DisplayName, m.Email, m.Status, m.RoleSlugs, m.LastSeenAtUnixMs, m.ActiveSessionCount)
                            {
                                RoleGrants = m.RoleGrants,
                                MustChangePassword = m.MustChangePassword,
                                CreatedAtUnixMs = m.CreatedAtUnixMs,
                            })]);
                            this.ApplyFilter();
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
                    await this.Search.OpenAsync(_query).ConfigureAwait(false);
                    if (!_loads.IsCurrent(ticket))
                    {
                        return;
                    }

                    this.ListErrorKey = this.Search.ErrorKey;
                }

                if (_can(AdminPermissions.RoleRead))
                {
                    try
                    {
                        (OpStatus roleStatus, OrganizationRoleDefinitionWire[] roles) = await roleClient
                            .ListOrganizationRolesAsync(ct).ConfigureAwait(false);
                        if (!_loads.IsCurrent(ticket))
                        {
                            return;
                        }

                        if (roleStatus == OpStatus.Ok)
                        {
                            this.Roles = roles;
                            // Which accounts are elevated is known only now.
                            this.ApplyFilter();
                        }
                        else if (roleStatus != OpStatus.Forbidden)
                        {
                            this.ListErrorKey = ScreenErrors.ForStatus(roleStatus);
                        }
                    }
                    catch (Exception ex) when (ScreenErrors.IsForbidden(ex))
                    {
                        // The member list stands; the role names stay as they were.
                    }
                }
            },
            ct).ConfigureAwait(false);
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
    internal RoleAuthority Authority()
    {
        Guid self = _selfId();
        return new RoleAuthority(this.Roles, _members.FirstOrDefault(m => m.MemberId == self)?.RoleSlugs ?? [], _can);
    }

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
                this.ApplyFilter();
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
            this.ApplyFilter();
        }

        this.Changed?.Invoke();
    }

    private void SetMembers(IReadOnlyList<MemberRow> rows)
    {
        if (!this.IsAdminList && _pinned is { } pinned && !rows.Any(r => r.MemberId == pinned.MemberId))
        {
            rows = [.. rows, pinned];
        }

        string[] names = new string[rows.Count];
        string[] emails = new string[rows.Count];
        int owners = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            MemberRow row = rows[i];
            names[i] = VietnameseText.Fold(row.DisplayName);
            emails[i] = VietnameseText.Fold(row.Email);
            if (row.Status != MemberStatus.Disabled && row.RoleSlugs.Contains(OwnerSlug, StringComparer.Ordinal))
            {
                owners++;
            }
        }

        this.HasLoaded = true;
        _members = rows;
        _foldedNames = names;
        _foldedEmails = emails;
        _activeOwnerCount = owners;
    }

    private void ReplaceRow(MemberRow old, MemberRow replacement)
    {
        List<MemberRow> rows = [.. _members];
        int index = rows.FindIndex(r => r.MemberId == old.MemberId);
        if (index >= 0)
        {
            rows[index] = replacement;
            this.SetMembers(rows);
            this.ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        string foldedQuery = VietnameseText.FoldQuery(_query);
        List<MemberRow> result = [];
        AccountCheck check = this.AppliedCheck;
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        HashSet<string> elevated = check == AccountCheck.Elevated
            ? [.. this.Roles.Where(static r => r.Priority >= PermissionCatalog.AdminPriority).Select(static r => r.Slug)]
            : [];
        for (int i = 0; i < _members.Count; i++)
        {
            MemberRow member = _members[i];
            if (!this.IsAdminList)
            {
                // Already searched by the server; the pinned row is for the member page only.
                if (member != _pinned || foldedQuery.Length == 0)
                {
                    result.Add(member);
                }

                continue;
            }

            if (_statusFilter is not null && member.Status != _statusFilter)
            {
                continue;
            }

            if (this.RowFilter is { } only && !only(member))
            {
                continue;
            }

            if (!AccountCheckRules.Matches(member, check, now, elevated))
            {
                continue;
            }

            if (foldedQuery.Length == 0
                || VietnameseText.ContainsPrefolded(_foldedNames[i], foldedQuery)
                || VietnameseText.ContainsPrefolded(_foldedEmails[i], foldedQuery))
            {
                result.Add(member);
            }
        }

        // The longest unseen comes first; every other choice keeps the order of the list.
        this.Visible = check is AccountCheck.Unseen30Days or AccountCheck.Unseen90Days
            ? [.. result.OrderBy(static r => r.LastSeenAtUnixMs)]
            : result;
    }
}
