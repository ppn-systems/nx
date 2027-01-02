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
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>
/// State of the pages of roles: the list with member counts and the comparison, and the draft of the role being
/// made, changed or copied.
/// </summary>
public sealed class RolesScreen
{
    /// <summary>The server lists at most this many members for administration.</summary>
    public const int MemberListLimit = 5000;

    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<Guid> _selfId;
    private IReadOnlyList<AdminMemberSnapshot>? _holders;
    private readonly LoadSequence _loads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IRoleSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private List<OrganizationRoleDefinitionWire> _roles = [];
    private long _pendingDeleteRevision;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live role client.</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    /// <param name="members">Accessor of the live member client, used to count who holds each role.</param>
    /// <param name="selfId">Accessor of the signed-in member id, used to find that member's own rank.</param>
    public RolesScreen(
        Func<IRoleSocketClient?> client,
        Func<string, bool> can,
        Func<IMemberSocketClient?>? members = null,
        Func<Guid>? selfId = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
        _members = members ?? (static () => null);
        _selfId = selfId ?? (static () => Guid.Empty);
        this.Comparison = new RoleComparison(() => _roles);
    }

    /// <summary>Gets the comparison view.</summary>
    public RoleComparison Comparison { get; }

    /// <summary>Gets or sets a value indicating whether the comparison is shown instead of the list.</summary>
    public bool IsComparing { get; set; }

    /// <summary>Gets or sets what is searched in the list of roles. It stays in this screen, never in an address.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>Gets or sets which roles the list shows: null all, true the built-in ones, false the ones made here.</summary>
    public bool? BuiltInOnly { get; set; }

    /// <summary>Gets a value indicating whether the list is narrowed.</summary>
    public bool IsFiltered => this.Search.Trim().Length > 0 || this.BuiltInOnly is not null;

    /// <summary>
    /// The roles of the list: of the chosen kind, and with every word searched in <paramref name="describe"/> of the role,
    /// accents and case ignored.
    /// </summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> Listed(Func<OrganizationRoleDefinitionWire, string> describe)
    {
        ArgumentNullException.ThrowIfNull(describe);
        string[] words = VietnameseText.FoldQuery(this.Search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return
        [
            .. _roles.Where(r => (this.BuiltInOnly is not { } builtIn || r.IsSystem == builtIn)
                && (words.Length == 0 || Holds(VietnameseText.Fold(describe(r)), words))),
        ];

        static bool Holds(string text, string[] words) => words.All(w => VietnameseText.ContainsPrefolded(text, w));
    }

    /// <summary>Takes away the search and the kind.</summary>
    public void ClearFilters()
    {
        this.Search = string.Empty;
        this.BuiltInOnly = null;
    }

    /// <summary>Gets a value indicating whether member counts can be shown.</summary>
    public bool HasMemberCounts => _holders is not null;

    /// <summary>Gets a value indicating whether the counts cover only the first <see cref="MemberListLimit"/> members.</summary>
    public bool AreCountsPartial => _holders is { Count: >= MemberListLimit };

    /// <summary>Gets the localization key of why the member counts could not be loaded, or null.</summary>
    public string? CountErrorKey { get; private set; }

    /// <summary>Gets what the signed-in member can grant.</summary>
    public RoleAuthority Authority
    {
        get
        {
            Guid self = _selfId();
            return new RoleAuthority(_roles, _holders?.FirstOrDefault(m => m.MemberId == self)?.RoleSlugs ?? [], _can);
        }
    }

    /// <summary>Returns how many members hold the role, or null when the portal cannot tell.</summary>
    public int? MemberCount(string slug) => this.CountHolders(new HashSet<string>(StringComparer.Ordinal) { slug });

    /// <summary>Returns whether the edit action is offered.</summary>
    public bool CanEdit(OrganizationRoleDefinitionWire role)
        => this.CanManage && !IsReadOnly(role) && this.Authority.Outranks(role.Priority)
            && (this.Authority.IsStandingOwner || !this.Authority.IsOwnerOnlyRole(role));

    /// <summary>Returns whether the delete action is offered.</summary>
    public bool CanDelete(OrganizationRoleDefinitionWire role)
        => this.CanEdit(role) && this.Authority.CanGrantRole(role);

    /// <summary>Returns the key that explains why a custom role offers no edit or delete, or null.</summary>
    public string? LockedReasonKey(OrganizationRoleDefinitionWire role)
    {
        ArgumentNullException.ThrowIfNull(role);
        if (!this.CanManage || role.IsSystem)
        {
            return null;
        }

        return !this.Authority.Outranks(role.Priority) ? "Roles_Locked_Priority"
            : !this.CanEdit(role) ? "Roles_Locked_OwnerOnly"
            : !this.CanDelete(role) ? "Roles_Locked_Permissions"
            : null;
    }

    /// <summary>The role with this code, or null.</summary>
    public OrganizationRoleDefinitionWire? Role(string slug) => this.Find(slug);

    /// <summary>Gets the roles of the organization.</summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> Roles => _roles;

    /// <summary>Gets the permission checklist: every known permission and every other entry a role holds, under headings.</summary>
    public IReadOnlyList<PermissionGroup> EditorCatalog { get; private set; } = [];

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the create/edit/delete buttons are shown.</summary>
    public bool CanManage => _can(AdminPermissions.RoleManage) && !this.IsBelowAdminRank;

    /// <summary>
    /// Gets a value indicating whether the member holds the role permission but ranks too low for the server to accept
    /// a role command. False while the member's own rank is unknown.
    /// </summary>
    public bool IsBelowAdminRank
        => _can(AdminPermissions.RoleManage)
            && this.Authority is { IsStandingOwner: false, Priority: < PermissionCatalog.AdminPriority };

    /// <summary>Returns whether a role holding <paramref name="nodes"/> cannot use the app at all.</summary>
    public static bool LacksUseOfApp(IEnumerable<string> nodes) => !nodes.Contains(PermissionCatalog.UseApp, StringComparer.Ordinal);

    /// <summary>The nodes among <paramref name="nodes"/> that the server refuses to a role of <paramref name="priority"/>.</summary>
    public static IReadOnlyList<string> RankBlocked(IEnumerable<string> nodes, int priority)
        => priority >= PermissionCatalog.AdminPriority
            ? []
            : [.. nodes.Where(static n => PermissionCatalog.Find(n) is { NeedsAdminRank: true }).Order(StringComparer.Ordinal)];

    /// <summary>The combined entry of the draft that already grants <paramref name="node"/>, or null.</summary>
    public string? CoveredBy(string node)
        => this.Draft?.Permissions.FirstOrDefault(e => PermissionCatalog.IsCombined(e) && PermissionCatalog.Expand(e).Contains(node));

    /// <summary>Gets the open role editor draft, or null.</summary>
    public RoleDraft? Draft { get; private set; }

    /// <summary>Gets the localization key of the last editor error, or null.</summary>
    public string? EditorErrorKey
    {
        get;
        private set
        {
            field = value;
            this.EditorFieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="EditorErrorKey"/> is about.</summary>
    public FormField EditorFieldInError { get; private set; }

    /// <summary>Gets the slug awaiting delete confirmation, or null.</summary>
    public string? PendingDeleteSlug { get; private set; }

    /// <summary>Gets the role awaiting delete confirmation, or null.</summary>
    public OrganizationRoleDefinitionWire? PendingDeleteRole
        => _roles.FirstOrDefault(r => string.Equals(r.Slug, this.PendingDeleteSlug, StringComparison.Ordinal));

    /// <summary>Gets the localization key of the last delete error, or null.</summary>
    public string? DeleteErrorKey { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the role was written by somebody else since the editor opened on it: the editor
    /// then offers to load the present state.
    /// </summary>
    public bool EditorNeedsLoad { get; private set; }

    /// <summary>Gets a value indicating whether the delete confirmation offers to load the present state.</summary>
    public bool DeleteNeedsLoad { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether the draft holds something that leaving would lose.</summary>
    public bool IsDraftChanged => this.Draft is { } draft && (draft.IsReviewing || draft.Content() != draft.Opened);

    /// <summary>The rank of a role whose holders do not manage other accounts: below the member's own.</summary>
    public short OrdinaryRank
        => this.Authority is { IsStandingOwner: false, Priority: { } own }
            ? (short)Math.Clamp(own - 1, 1, RoleDraft.OrdinaryRank)
            : RoleDraft.OrdinaryRank;

    /// <summary>
    /// Gets a value indicating whether the member may answer that a role manages other accounts: such a role ranks
    /// <see cref="PermissionCatalog.AdminPriority"/>, which only somebody above it may give.
    /// </summary>
    public bool CanManageAccountsAnswer => this.Authority.Outranks(PermissionCatalog.AdminPriority);

    /// <summary>
    /// Sets the rank from the answer to "does it manage other accounts?". A present role keeps its own rank on the side
    /// it was on, so that answering back and forth changes nothing.
    /// </summary>
    public void SetManagesAccounts(bool manages)
    {
        if (this.Draft is not { } draft || draft.ManagesAccounts == manages || (manages && !this.CanManageAccountsAnswer))
        {
            return;
        }

        draft.Priority = draft.Original is { } saved && (saved.Priority >= PermissionCatalog.AdminPriority) == manages
            ? saved.Priority
            : manages ? (short)PermissionCatalog.AdminPriority : this.OrdinaryRank;
    }

    /// <summary>Sets the name; the code of a new role follows it until the member writes one.</summary>
    public void SetName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (this.Draft is { } draft)
        {
            draft.DisplayName = name;
            this.FillCode(draft);
        }
    }

    /// <summary>
    /// The roles whose holders somebody with this draft's role could manage: ranked below it and holding nothing it
    /// lacks. Empty when the role cannot manage accounts at all.
    /// </summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> ManageableRoles()
    {
        if (this.Draft is not { } draft || !draft.ManagesAccounts)
        {
            return [];
        }

        Dictionary<string, PermissionSource> held = RoleCompiler.Effective(draft.Permissions, draft.Inherits, _roles);
        if (!held.ContainsKey(AdminPermissions.MemberUpdate) && !held.ContainsKey(AdminPermissions.MemberDisable)
            && !held.ContainsKey(AdminPermissions.RoleAssign))
        {
            return [];
        }

        return
        [
            .. _roles.Where(r => r.Slug != draft.Slug && r.Priority < draft.Priority
                && RoleCompiler.Effective(r, _roles).Keys.All(held.ContainsKey)),
        ];
    }

    /// <summary>Returns whether <paramref name="role"/> is a built-in role that cannot be edited or deleted.</summary>
    public static bool IsReadOnly(OrganizationRoleDefinitionWire role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return role.IsSystem;
    }

    /// <summary>Loads the roles.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IRoleSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                (OpStatus status, OrganizationRoleDefinitionWire[] roles) = await client
                    .ListOrganizationRolesAsync(ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status == OpStatus.Ok)
                {
                    _roles = [.. roles];
                    this.RebuildCatalog();

                    await this.LoadHoldersAsync(ticket, ct).ConfigureAwait(false);
                }
                else
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(status);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opens the editor for a new custom role.</summary>
    public void OpenCreate()
    {
        this.Draft = new RoleDraft { Priority = this.OrdinaryRank };
        this.Draft.Opened = this.Draft.Content();
        this.EditorErrorKey = null;
        this.EditorNeedsLoad = false;
        this.RebuildCatalog();
    }

    /// <summary>Opens the editor for a new role started from <paramref name="source"/>.</summary>
    public void OpenCopy(OrganizationRoleDefinitionWire source)
    {
        ArgumentNullException.ThrowIfNull(source);
        this.OpenCreate();
        this.StartFrom(source);
        this.Draft!.Opened = this.Draft.Content();
    }

    /// <summary>
    /// Gives the new role the permissions of <paramref name="source"/> that the member may grant, as individual
    /// permissions without inheritance, and records what was left out; null empties them. Name, code and rank stay:
    /// starting from a role never answers whether this one manages accounts.
    /// </summary>
    public void StartFrom(OrganizationRoleDefinitionWire? source)
    {
        if (this.Draft is not { IsEdit: false } draft)
        {
            return;
        }

        draft.Permissions.Clear();
        draft.Inherits.Clear();
        draft.Omitted.Clear();
        draft.CopiedFrom = source;
        if (source is null)
        {
            return;
        }

        RoleAuthority authority = this.Authority;
        IReadOnlyDictionary<string, PermissionSource> held = RoleCompiler.Effective(source, _roles);
        foreach (PermissionGroup group in PermissionGroup.Arrange(held.Keys))
        {
            foreach (string node in group.Nodes)
            {
                string? reason = PermissionCatalog.Find(node) is { ExplicitOnly: true } ? "Roles_Omitted_Explicit"
                    : !authority.CanGrant(node) ? "Roles_Omitted_NotHeld"
                    : !draft.CanAddPermission ? "Roles_Omitted_Limit"
                    : null;
                if (reason is null)
                {
                    _ = draft.Permissions.Add(node);
                }
                else
                {
                    draft.Omitted.Add(new OmittedGrant(node, reason));
                }
            }
        }

        this.RebuildCatalog();
    }

    /// <summary>
    /// The permission list of the editor under its headings, narrowed to the entries whose node or
    /// <paramref name="describe"/> text holds every word typed (accents and case ignored).
    /// </summary>
    public IReadOnlyList<PermissionGroup> EditorGroups(Func<string, string> describe)
    {
        ArgumentNullException.ThrowIfNull(describe);
        string[] words = VietnameseText.FoldQuery(this.Draft?.Search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return this.EditorCatalog;
        }

        List<PermissionGroup> result = [];
        foreach (PermissionGroup group in this.EditorCatalog)
        {
            List<string> nodes = [];
            foreach (string node in group.Nodes)
            {
                string text = VietnameseText.Fold(node + " " + describe(node));
                if (words.All(w => VietnameseText.ContainsPrefolded(text, w)))
                {
                    nodes.Add(node);
                }
            }

            if (nodes.Count > 0)
            {
                result.Add(group with { Nodes = nodes });
            }
        }

        return result;
    }

    /// <summary>Returns whether the box of <paramref name="entry"/> can be used: unticking is always possible.</summary>
    public bool CanToggle(string entry)
        => this.Draft is { } draft
            && (draft.Permissions.Contains(entry) || (draft.CanAddPermission && this.Authority.CanGrant(entry)));

    /// <summary>Returns the key that explains why a box cannot be ticked, or null.</summary>
    public string? BlockedReasonKey(string entry)
        => this.Draft is { } draft && !draft.Permissions.Contains(entry) && !this.Authority.CanGrant(entry)
            ? PermissionCatalog.IsOwnerOnly(entry) ? "Roles_Blocked_OwnerOnly" : "Roles_Blocked_NotHeld"
            : null;

    /// <summary>The nodes a group box ticks: the grantable ones that need not be named one by one.</summary>
    public IReadOnlyList<string> GroupTargets(PermissionGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        RoleAuthority authority = this.Authority;
        return
        [
            .. group.Nodes.Where(n => !PermissionCatalog.IsCombined(n)
                && PermissionCatalog.Find(n) is not { ExplicitOnly: true }
                && authority.CanGrant(n)),
        ];
    }

    /// <summary>
    /// Ticks <see cref="GroupTargets"/> of the listed group, or unticks every listed one. Explicit-only permissions are
    /// never ticked this way.
    /// </summary>
    public void SetGroup(PermissionGroup group, bool ticked)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (this.Draft is not { } draft)
        {
            return;
        }

        if (!ticked)
        {
            draft.Permissions.ExceptWith(group.Nodes);
            return;
        }

        foreach (string node in this.GroupTargets(group))
        {
            if (draft.CanAddPermission)
            {
                _ = draft.Permissions.Add(node);
            }
        }
    }

    /// <summary>Returns whether the draft may inherit from <paramref name="parent"/>; unticking is always possible.</summary>
    public bool CanToggleInherit(OrganizationRoleDefinitionWire parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return this.Draft is { } draft
            && (draft.Inherits.Contains(parent.Slug)
                || (draft.CanAddInherit
                    && this.Authority.CanGrantRole(parent)
                    && !(draft.IsEdit && RoleCompiler.SelfAndDependents(draft.Slug, _roles).Contains(parent.Slug))));
    }

    /// <summary>What saving the draft would change.</summary>
    public RoleChanges Changes()
    {
        if (this.Draft is not { } draft)
        {
            return new RoleChanges([], [], null);
        }

        IReadOnlyDictionary<string, PermissionSource> before = draft.IsEdit && this.Find(draft.Slug) is { } saved
            ? RoleCompiler.Effective(saved, _roles)
            : new Dictionary<string, PermissionSource>(StringComparer.Ordinal);
        IReadOnlyDictionary<string, PermissionSource> after = RoleCompiler.Effective(draft.Permissions, draft.Inherits, _roles);
        int? affected = draft.IsEdit ? this.CountHolders(RoleCompiler.SelfAndDependents(draft.Slug, _roles)) : 0;
        List<string> added = Missing(after.Keys, before.Keys);
        List<string> removed = Missing(before.Keys, after.Keys);
        OrganizationRoleDefinitionWire? original = draft.Original;
        List<string> addedEntries = Missing(draft.Permissions, original?.Permissions ?? []);
        List<string> removedEntries = Missing(original?.Permissions ?? [], draft.Permissions);
        bool entriesDiffer = !addedEntries.SequenceEqual(added) || !removedEntries.SequenceEqual(removed);
        return new RoleChanges(added, removed, affected)
        {
            OldName = original is not null && original.DisplayName != draft.DisplayName.Trim() ? original.DisplayName : null,
            OldPriority = original is not null && original.Priority != draft.Priority ? original.Priority : null,
            AddedParents = Missing(draft.Inherits, original?.Inherits ?? []),
            RemovedParents = Missing(original?.Inherits ?? [], draft.Inherits),
            AddedEntries = entriesDiffer ? addedEntries : [],
            RemovedEntries = entriesDiffer ? removedEntries : [],
        };
    }

    /// <summary>
    /// Checks the form against a freshly read role list and shows the summary of the changes; nothing is changed on the
    /// server.
    /// </summary>
    public async Task<bool> ReviewAsync(CancellationToken ct = default)
    {
        IRoleSocketClient? client = _client();
        RoleDraft? draft = this.Draft;
        if (client is null || draft is null || this.IsBusy)
        {
            return false;
        }

        this.FillCode(draft);
        if (this.Problem(draft) is { Key: { } problem, Field: FormField faulty })
        {
            this.EditorErrorKey = problem;
            this.EditorFieldInError = faulty;
            draft.IsReviewing = false;
            return false;
        }

        Reread read = Reread.Fresh;
        string? refusal = null;
        this.EditorNeedsLoad = false;
        draft.IsReviewing = await _command.RunAsync(
            async () =>
            {
                read = await this.RereadAsync(client, draft, ct).ConfigureAwait(false);
                // A form that is still good against the list just read has nothing to refuse.
                refusal = read == Reread.Unreadable ? "Roles_Error_Reload"
                    : read == Reread.Gone ? "Roles_Error_Gone"
                    : read == Reread.Changed ? "Roles_Error_Changed"
                    : read == Reread.Faulty ? this.Problem(draft).Key
                    : null;
                return refusal is null ? OpStatus.Ok : OpStatus.Conflict;
            },
            k => this.EditorErrorKey = k,
            ct,
            _ => refusal!).ConfigureAwait(false);
        this.EditorFieldInError = read == Reread.Faulty ? this.Problem(draft).Field : FormField.None;
        this.EditorNeedsLoad = read is Reread.Changed or Reread.Gone;
        return draft.IsReviewing;
    }

    /// <summary>Returns from the summary to the form.</summary>
    public void BackToForm()
    {
        if (this.Draft is { } draft)
        {
            draft.IsReviewing = false;
            this.EditorErrorKey = null;
        }
    }

    /// <summary>Opens the editor for an existing custom role; system roles are read-only and ignored.</summary>
    public void OpenEdit(OrganizationRoleDefinitionWire role)
    {
        ArgumentNullException.ThrowIfNull(role);
        if (IsReadOnly(role))
        {
            return;
        }

        RoleDraft draft = new()
        {
            Slug = role.Slug,
            DisplayName = role.DisplayName,
            Priority = role.Priority,
            IsEdit = true,
            Original = role,
        };
        foreach (string node in role.Permissions)
        {
            _ = draft.Permissions.Add(node);
        }

        foreach (string slug in role.Inherits)
        {
            _ = draft.Inherits.Add(slug);
        }

        draft.Opened = draft.Content();
        this.Draft = draft;
        this.EditorErrorKey = null;
        this.EditorNeedsLoad = false;
        this.RebuildCatalog();
    }

    /// <summary>Closes the editor.</summary>
    public void CloseEditor() => this.Draft = null;

    /// <summary>
    /// Loads the roles as they are now. An editor of an existing role is opened again on the present one, or closed when
    /// the role is gone; the draft of a new role is kept. Nothing is sent.
    /// </summary>
    public async Task LoadPresentAsync(CancellationToken ct = default)
    {
        IRoleSocketClient? client = _client();
        RoleDraft? draft = this.Draft;
        if (client is null || draft is null || this.IsBusy)
        {
            return;
        }

        bool loaded = await _command.RunAsync(
            () => this.ReadRolesAsync(client, ct),
            k => this.EditorErrorKey = k,
            ct,
            static _ => "Roles_Error_Reload").ConfigureAwait(false);
        if (!loaded || !ReferenceEquals(this.Draft, draft))
        {
            return;
        }

        this.EditorNeedsLoad = false;
        if (!draft.IsEdit)
        {
            this.RebuildCatalog();
        }
        else if (this.Find(draft.Slug) is { } present)
        {
            this.OpenEdit(present);
        }
        else
        {
            this.Draft = null;
        }
    }

    /// <summary>Saves the draft with <c>UpsertOrganizationRole</c>; on failure the editor stays open.</summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        IRoleSocketClient? client = _client();
        RoleDraft? draft = this.Draft;
        if (client is null || draft is null || this.IsBusy)
        {
            return false;
        }

        this.FillCode(draft);
        if (this.Problem(draft) is { Key: { } problem, Field: FormField faulty })
        {
            this.EditorErrorKey = problem;
            this.EditorFieldInError = faulty;
            draft.IsReviewing = false;
            return false;
        }

        this.EditorNeedsLoad = false;
        OpStatus? answer = null;
        bool saved = await _command.RunAsync(
            async () =>
            {
                OpStatus status = await UpsertAsync(client, draft, ct).ConfigureAwait(false);

                // Somebody took the code made from the name: the next free one is tried, once.
                if (status == OpStatus.Stale && !draft.IsEdit && !draft.IsSlugTyped
                    && await this.ReadRolesAsync(client, ct).ConfigureAwait(false) == OpStatus.Ok)
                {
                    this.FillCode(draft);
                    status = await UpsertAsync(client, draft, ct).ConfigureAwait(false);
                }

                answer = status;
                return status;
            },
            k => this.EditorErrorKey = k,
            ct,
            status => status == OpStatus.Forbidden ? "Roles_Error_Forbidden"
                : status == OpStatus.Stale ? (draft.IsEdit ? "Roles_Error_Changed" : "Roles_Error_SlugTaken")
                : status == OpStatus.NotFound && draft.IsEdit ? "Roles_Error_Gone"
                : status == OpStatus.Conflict ? "Roles_Error_Limit"
                : ScreenErrors.ForStatus(status))
            .ConfigureAwait(false);
        if (!saved)
        {
            draft.ShowsCode |= answer == OpStatus.Stale && !draft.IsEdit;
            this.EditorFieldInError = answer == OpStatus.Stale && !draft.IsEdit ? FormField.Slug : FormField.None;

            // Back to the form, with what was typed.
            if (answer == OpStatus.Stale || (answer == OpStatus.NotFound && draft.IsEdit))
            {
                this.EditorNeedsLoad = true;
                draft.IsReviewing = false;
            }
            else if (answer == OpStatus.Conflict)
            {
                draft.IsReviewing = false;
            }

            return false;
        }

        this.Draft = null;
        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Asks for delete confirmation; system roles are ignored.</summary>
    public void RequestDelete(OrganizationRoleDefinitionWire role)
    {
        ArgumentNullException.ThrowIfNull(role);
        if (IsReadOnly(role))
        {
            return;
        }

        this.DeleteErrorKey = null;
        this.DeleteNeedsLoad = false;
        _pendingDeleteRevision = role.Revision;
        this.PendingDeleteSlug = role.Slug;
    }

    /// <summary>Cancels the delete confirmation.</summary>
    public void CancelDelete() => this.PendingDeleteSlug = null;

    /// <summary>
    /// Loads the roles as they are now, so the confirmation is about the present role; it closes when the role is gone.
    /// Nothing is deleted.
    /// </summary>
    public async Task LoadPresentForDeleteAsync(CancellationToken ct = default)
    {
        IRoleSocketClient? client = _client();
        string? slug = this.PendingDeleteSlug;
        if (client is null || slug is null || this.IsBusy)
        {
            return;
        }

        if (!await _command.RunAsync(
            () => this.ReadRolesAsync(client, ct),
            k => this.DeleteErrorKey = k,
            ct,
            static _ => "Roles_Error_Reload").ConfigureAwait(false))
        {
            return;
        }

        this.DeleteNeedsLoad = false;
        this.RebuildCatalog();
        if (this.Find(slug) is { } present)
        {
            _pendingDeleteRevision = present.Revision;
        }
        else
        {
            this.PendingDeleteSlug = null;
        }
    }

    /// <summary>Deletes the confirmed role and removes it from the list on success.</summary>
    public async Task<bool> ConfirmDeleteAsync(CancellationToken ct = default)
    {
        IRoleSocketClient? client = _client();
        string? slug = this.PendingDeleteSlug;
        if (client is null || slug is null || this.IsBusy)
        {
            return false;
        }

        this.DeleteNeedsLoad = false;
        OpStatus? answer = null;
        if (!await _command.RunAsync(
            async () => (answer = await client.DeleteOrganizationRoleAsync(slug, _pendingDeleteRevision, ct).ConfigureAwait(false)).Value,
            k => this.DeleteErrorKey = k,
            ct,
            static status => status == OpStatus.Forbidden ? "Roles_Error_Forbidden"
                : status == OpStatus.Conflict ? "Roles_Error_Inherited"
                : status == OpStatus.Stale ? "Roles_Error_Changed"
                : status == OpStatus.NotFound ? "Roles_Error_Gone"
                : ScreenErrors.ForStatus(status)).ConfigureAwait(false))
        {
            this.DeleteNeedsLoad = answer is OpStatus.Stale or OpStatus.NotFound;
            return false;
        }

        _ = _roles.RemoveAll(r => string.Equals(r.Slug, slug, StringComparison.Ordinal));
        this.PendingDeleteSlug = null;
        this.RebuildCatalog();
        return true;
    }

    private static async Task<OpStatus> UpsertAsync(IRoleSocketClient client, RoleDraft draft, CancellationToken ct)
    {
        string[] permissions = [.. draft.Permissions];
        Array.Sort(permissions, StringComparer.Ordinal);
        string[] inherits = [.. draft.Inherits];
        Array.Sort(inherits, StringComparer.Ordinal);
        (OpStatus status, _) = await client.UpsertOrganizationRoleAsync(
            draft.Slug.Trim().ToLowerInvariant(),
            draft.DisplayName.Trim(),
            draft.Priority,
            permissions,
            inherits,
            draft.Original?.Revision ?? 0,
            ct).ConfigureAwait(false);
        return status;
    }

    private void FillCode(RoleDraft draft)
    {
        if (!draft.IsEdit && !draft.IsSlugTyped)
        {
            draft.SetAutoSlug(RoleSlug.Free(draft.DisplayName, _roles.Select(static r => r.Slug)));
        }
    }

    private static List<string> Missing(IEnumerable<string> from, IEnumerable<string> other)
        => [.. from.Except(other, StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private async Task<OpStatus> ReadRolesAsync(IRoleSocketClient client, CancellationToken ct)
    {
        (OpStatus status, OrganizationRoleDefinitionWire[] roles) = await client.ListOrganizationRolesAsync(ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            _roles = [.. roles];
        }

        return status;
    }

    // What reading the roles again says about sending the draft over them.
    private async Task<Reread> RereadAsync(IRoleSocketClient client, RoleDraft draft, CancellationToken ct)
    {
        try
        {
            (OpStatus status, OrganizationRoleDefinitionWire[] roles) = await client.ListOrganizationRolesAsync(ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                return Reread.Unreadable;
            }

            _roles = [.. roles];
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            return Reread.Unreadable;
        }

        this.RebuildCatalog();
        if (draft.Original is not { } opened)
        {
            this.FillCode(draft);
            return this.Problem(draft).Key is null ? Reread.Fresh : Reread.Faulty;
        }

        OrganizationRoleDefinitionWire? now = this.Find(opened.Slug);
        return now is null ? Reread.Gone
            : now.Revision != opened.Revision ? Reread.Changed
            : Reread.Fresh;
    }

    private OrganizationRoleDefinitionWire? Find(string slug)
        => _roles.Find(r => string.Equals(r.Slug, slug, StringComparison.Ordinal));

    private (string? Key, FormField Field) Problem(RoleDraft draft)
    {
        if (!draft.IsWithinLimits)
        {
            return (ScreenErrors.ForStatus(OpStatus.Invalid), FormField.None);
        }

        if (string.IsNullOrWhiteSpace(draft.Slug) || string.IsNullOrWhiteSpace(draft.DisplayName))
        {
            return ("Roles_Error_Name", FormField.Name);
        }

        // A rank the member types stays below their own; a rank the role already has is left to the server.
        if (draft.Priority != draft.Original?.Priority && !this.Authority.Outranks(draft.Priority))
        {
            return ("Roles_Error_Rank", FormField.None);
        }

        // Such a role could not be told from the system one anywhere roles are listed.
        if (RoleNaming.IsSystemName(draft.DisplayName))
        {
            return ("Roles_Error_SystemName", FormField.Name);
        }

        // Saving a new role under a taken code would replace that role on the server.
        return !draft.IsEdit && this.Find(draft.Slug.Trim().ToLowerInvariant()) is not null
            ? ("Roles_Error_SlugTaken", FormField.Slug)
            : (null, FormField.None);
    }

    private int? CountHolders(IReadOnlySet<string> slugs)
        => _holders?.Count(m => !IsErased(m) && m.RoleSlugs.Any(slugs.Contains));

    private static bool IsErased(AdminMemberSnapshot m)
        => m.Status == MemberStatus.Disabled && string.IsNullOrEmpty(m.DisplayName) && string.IsNullOrEmpty(m.Email);

    // One request for the whole list, never one per role. The server also asks for a member-administration permission.
    private async Task LoadHoldersAsync(long ticket, CancellationToken ct)
    {
        this.CountErrorKey = null;
        IMemberSocketClient? members = _members();
        if (members is null
            || !_can(AdminPermissions.MemberRead)
            || !(_can(AdminPermissions.MemberUpdate) || _can(AdminPermissions.MemberDisable)))
        {
            _holders = null;
            return;
        }

        try
        {
            (OpStatus status, IReadOnlyList<AdminMemberSnapshot> list) = await members.ListMembersForAdminAsync(ct).ConfigureAwait(false);
            if (!_loads.IsCurrent(ticket))
            {
                return;
            }

            _holders = status == OpStatus.Ok ? list : null;
            if (status is not (OpStatus.Ok or OpStatus.Forbidden))
            {
                this.CountErrorKey = ScreenErrors.ForStatus(status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            if (_loads.IsCurrent(ticket))
            {
                _holders = null;
                this.CountErrorKey = ScreenErrors.IsForbidden(ex) ? null : ScreenErrors.ForException(ex);
            }
        }
    }

    // Every known permission, whatever any role or the draft holds besides, and the combined entries in use.
    private void RebuildCatalog()
    {
        IEnumerable<string> held = _roles.SelectMany(static r => r.Permissions).Concat(this.Draft?.Permissions ?? Enumerable.Empty<string>());
        this.EditorCatalog = PermissionGroup.Arrange(PermissionCatalog.All.Select(static p => p.Node).Concat(held));
    }

    private enum Reread
    {
        Fresh,
        Unreadable,
        Gone,
        Changed,
        Faulty,
    }
}
