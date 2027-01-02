// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Units;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>
/// State of the <c>/units/{id}</c> page: assigned members, add picker and one Save that sends only who was added and
/// removed. With the right to read the administration list the page names everybody from it; without it the names come
/// from the member search and from single profiles, and a member whose name cannot be read stays listed.
/// </summary>
public sealed class OrganizationUnitMembersScreen : IDisposable
{
    private readonly LoadSequence _loads = new();
    private readonly LoadSequence _nameLoads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IOrganizationUnitSocketClient?> _units;
    private readonly Func<IMemberSocketClient?> _identity;
    private readonly Func<string, bool> _can;
    private readonly Guid _unitId;
    private readonly HashSet<Guid> _original = [];
    private readonly HashSet<Guid> _selected = [];
    private List<AdminMemberSnapshot> _directory = [];
    private string[] _foldedNames = [];
    private string[] _foldedEmails = [];
    private string _query = string.Empty;
    private string _foldedQuery = string.Empty;
    private string _pickerQuery = string.Empty;
    private string _foldedPickerQuery = string.Empty;
    private bool _fromDirectory = true;
    private bool _namesRefused;
    private long _loadedTicket;
    private long _namingTicket;
    private readonly Dictionary<Guid, Person> _people = [];
    private readonly HashSet<Guid> _nameless = [];
    private readonly MemberSearch _search;
    private List<MemberRow> _assigned = [];
    private List<MemberRow> _candidates = [];

    /// <summary>Service limit of a unit name (wire bound minus <see cref="WireBounds.TextSlack"/>); used as the <c>maxlength</c> of the unit name input.</summary>
    public const int UnitNameMaxLength = UpsertOrganizationUnit.MaxName - WireBounds.TextSlack;

    /// <summary>Initializes the screen for one unit.</summary>
    public OrganizationUnitMembersScreen(
        Guid unitId,
        Func<IOrganizationUnitSocketClient?> units,
        Func<IMemberSocketClient?> identity,
        Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(can);
        _unitId = unitId;
        _units = units;
        _identity = identity;
        _can = can;
        _search = new MemberSearch(identity, pageSize: MemberSearchSnapshot.MaxPageSize);
        _search.Changed += this.OnSearchChanged;
    }

    /// <summary>Most members one unit holds (<c>OrganizationUnitRules.MaxAssignedMembers</c>).</summary>
    public const int MaxMembers = SetOrganizationUnitMembers.MaxChangedMemberIds;

    /// <summary>Raised when the member lists are settled, so the page can show them while the name is still on its way.</summary>
    public event Action? Changed;

    /// <summary>Gets the name of the unit, or null while it is not known.</summary>
    public string? UnitName { get; private set; }

    /// <summary>Gets or sets the search text of the list of members.</summary>
    public string Query
    {
        get => _query;
        set
        {
            _query = value ?? string.Empty;
            _foldedQuery = VietnameseText.FoldQuery(_query);
            this.Rebuild();
        }
    }

    /// <summary>Gets or sets the search text of the members that can be added.</summary>
    public string PickerQuery
    {
        get => _pickerQuery;
        set
        {
            _pickerQuery = value ?? string.Empty;
            _foldedPickerQuery = VietnameseText.FoldQuery(_pickerQuery);
            _search.SetQuery(_pickerQuery);
            this.Rebuild();
        }
    }

    /// <summary>Gets a value indicating whether the page is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether the lists arrived at least once.</summary>
    public bool HasLoaded => _loadedTicket != 0;

    /// <summary>Gets the localization key of the last load error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets the localization key of the last save error, or null.</summary>
    public string? SaveErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether the manage buttons are shown.</summary>
    public bool CanManage => _can(AdminPermissions.UnitManage);

    /// <summary>Gets a value indicating whether the page can offer members to add.</summary>
    public bool CanSearch => this.CanManage && (_fromDirectory || _can(AdminPermissions.MemberRead));

    /// <summary>Gets the search behind the members to add, or null when they come from the administration list.</summary>
    public MemberSearch? Search => _fromDirectory ? null : _search;

    /// <summary>Gets a value indicating whether an empty list of members to add means that there is nobody.</summary>
    public bool ShowsCandidatesEmpty => _candidates.Count == 0
        && (_fromDirectory || (!_search.IsLoading && _search.ErrorKey is null && !_search.HasMore && !_search.HasNoMatches));

    /// <summary>Gets a value indicating whether more names of assigned members can be asked for.</summary>
    public bool HasUnreadNames => !_fromDirectory && !_namesRefused && this.Unread().Any();

    /// <summary>Gets a value indicating whether names are being asked for.</summary>
    public bool IsNaming => _namingTicket != 0 && _namingTicket == _loadedTicket;

    /// <summary>Gets a value indicating whether the edits are more than one command carries.</summary>
    public bool HasTooManyChanges => this.ChangeCount > SetOrganizationUnitMembers.MaxChangedMemberIds;

    /// <summary>Gets the counts of the last successful save, or null.</summary>
    public (int Added, int Removed)? LastResult { get; private set; }

    /// <summary>Gets a value indicating whether the selection differs from the loaded state.</summary>
    public bool IsDirty => !_selected.SetEquals(_original);

    /// <summary>Gets a value indicating whether the selection can be saved (dirty and within the wire cap; enables Save).</summary>
    public bool CanSave => this.IsDirty && _selected.Count <= OrganizationUnitMembersScreen.MaxMembers && !this.HasTooManyChanges;

    /// <summary>Gets a value indicating whether another member can still be selected.</summary>
    public bool CanAddMore => _selected.Count < OrganizationUnitMembersScreen.MaxMembers;

    /// <summary>Gets a value indicating whether unsaved edits exist (defers silent updates).</summary>
    public bool HasOpenDialog => this.IsDirty;

    /// <summary>Gets how many members the draft adds, on all pages of the list.</summary>
    public int AddedCount => _selected.Count(id => !_original.Contains(id));

    /// <summary>Gets how many members the draft takes out, on all pages of the list.</summary>
    public int RemovedCount => _original.Count(id => !_selected.Contains(id));

    /// <summary>Returns whether the draft adds this member, who is not saved yet.</summary>
    public bool IsAdded(Guid memberId) => _selected.Contains(memberId) && !_original.Contains(memberId);

    /// <summary>Gets the selected members matching <see cref="Query"/>, by name.</summary>
    public IReadOnlyList<MemberRow> Assigned => _assigned;

    /// <summary>Gets the members that can be added and match <see cref="PickerQuery"/>.</summary>
    public IReadOnlyList<MemberRow> Candidates => _candidates;

    /// <summary>Gets the text of an empty list of selected members.</summary>
    public string AssignedEmptyKey => _foldedQuery.Length > 0 ? "Members_NoMatch" : "UnitMembers_NoneAssigned";

    /// <summary>Gets the text of an empty list of members still to add.</summary>
    public string CandidatesEmptyKey => _foldedPickerQuery.Length > 0 ? "Members_NoMatch" : "UnitMembers_NoCandidates";

    /// <summary>Loads the current assignment, the members' names and the unit's name.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IOrganizationUnitSocketClient? units = _units();
        IMemberSocketClient? identity = _identity();
        if (units is null || identity is null)
        {
            return;
        }

        Task name = this.LoadNameAsync(units, ct);
        long loaded = 0;
        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                (OpStatus status, Guid[] ids) = await units.ListOrganizationUnitMembersAsync(_unitId, ct).ConfigureAwait(false);
                OpStatus dirStatus = OpStatus.Forbidden;
                IReadOnlyList<AdminMemberSnapshot> dir = [];
                if (status == OpStatus.Ok && MemberReading.CanReadAdminList(_can))
                {
                    (dirStatus, dir) = await identity.ListMembersForAdminAsync(ct).ConfigureAwait(false);
                }

                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status != OpStatus.Ok)
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(status);
                }
                else if (dirStatus is not (OpStatus.Ok or OpStatus.Forbidden))
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(dirStatus);
                }
                else
                {
                    _fromDirectory = dirStatus == OpStatus.Ok;
                    this.TakeDirectory(dir);
                    _people.Clear();
                    _nameless.Clear();
                    _namesRefused = false;
                    _search.Close();
                    _original.Clear();
                    _selected.Clear();
                    foreach (Guid id in ids)
                    {
                        _ = _original.Add(id);
                        _ = _selected.Add(id);
                    }

                    this.Rebuild();
                    loaded = ticket;
                    _loadedTicket = ticket;
                }
            },
            ct).ConfigureAwait(false);
        this.Changed?.Invoke();
        if (!_fromDirectory && loaded != 0 && _loads.IsCurrent(loaded))
        {
            if (_can(AdminPermissions.MemberRead))
            {
                await _search.OpenAsync(_pickerQuery).ConfigureAwait(false);
            }

            await this.LoadMoreNamesAsync(ct).ConfigureAwait(false);
        }

        await name.ConfigureAwait(false);
    }

    /// <summary>
    /// Asks for the profiles of the next assigned members that have no name yet, at most
    /// <see cref="MemberReading.LookupBudget"/> of them: the server limits how often it may be asked.
    /// </summary>
    public async Task LoadMoreNamesAsync(CancellationToken ct = default)
    {
        IMemberSocketClient? identity = _identity();
        // One reading per load: a newer load starts its own, and the older one stops.
        long load = _loadedTicket;
        if (identity is null || _fromDirectory || _namingTicket == load)
        {
            return;
        }

        _namingTicket = load;
        try
        {
            foreach (Guid id in this.Unread().Take(MemberReading.LookupBudget).ToList())
            {
                (OpStatus status, MemberProfileSnapshot? profile) = await identity.GetMemberProfileAsync(id, ct).ConfigureAwait(false);
                if (load != _loadedTicket)
                {
                    break;
                }

                if (status == OpStatus.Ok && profile is not null && !string.IsNullOrWhiteSpace(profile.DisplayName))
                {
                    this.Know(id, profile.DisplayName, profile.Email);
                }
                else if (status is OpStatus.Ok or OpStatus.NotFound)
                {
                    _ = _nameless.Add(id);
                }
                else
                {
                    // A limit or a fault: the rest keeps the neutral text and can be asked for again.
                    _namesRefused = status == OpStatus.Forbidden;
                    break;
                }
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            _namesRefused = ScreenErrors.IsForbidden(ex);
        }
        finally
        {
            if (_namingTicket == load)
            {
                _namingTicket = 0;
            }
        }

        this.Rebuild();
        this.Changed?.Invoke();
    }

    /// <summary>Adds a member to the pending selection.</summary>
    public void Add(Guid memberId)
    {
        if (this.IsBusy)
        {
            return;
        }

        this.LastResult = null;
        if (!_selected.Contains(memberId) && !this.CanAddMore)
        {
            this.SaveErrorKey = "Units_Error_TooManyMembers";
            return;
        }

        if (_selected.Add(memberId))
        {
            this.Rebuild();
        }
    }

    /// <summary>Removes a member from the pending selection.</summary>
    public void Remove(Guid memberId)
    {
        if (this.IsBusy)
        {
            return;
        }

        this.LastResult = null;
        if (_selected.Remove(memberId))
        {
            this.Rebuild();
        }
    }

    /// <summary>Drops the draft: the list shows what is saved. Nothing is sent.</summary>
    public void Discard()
    {
        if (this.IsBusy)
        {
            return;
        }

        this.LastResult = null;
        this.SaveErrorKey = null;
        _selected.Clear();
        _selected.UnionWith(_original);
        this.Rebuild();
    }

    /// <summary>
    /// Sends who was added and who was removed, never the whole list, then loads the unit again, so that the page shows
    /// what other administrators saved in the meantime.
    /// </summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        IOrganizationUnitSocketClient? client = _units();
        if (client is null || this.IsBusy || !this.CanSave)
        {
            return false;
        }

        Guid[] add = [.. _selected.Where(id => !_original.Contains(id))];
        Guid[] remove = [.. _original.Where(id => !_selected.Contains(id))];
        int added = 0;
        int removed = 0;
        bool saved = await _command.RunAsync(
            async () =>
            {
                (OpStatus status, added, removed) = await client
                    .ChangeOrganizationUnitMembersAsync(_unitId, add, remove, ct).ConfigureAwait(false);
                return status;
            },
            k => this.SaveErrorKey = k,
            ct,
            static status => status == OpStatus.Invalid ? "Units_Error_TooManyMembers" : ScreenErrors.ForStatus(status)).ConfigureAwait(false);
        if (!saved)
        {
            return false;
        }

        _original.Clear();
        _original.UnionWith(_selected);
        this.LastResult = (added, removed);
        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _search.Changed -= this.OnSearchChanged;
        _search.Dispose();
    }

    private int ChangeCount => this.AddedCount + this.RemovedCount;

    private IEnumerable<Guid> Unread()
        => _selected.Where(id => !_people.ContainsKey(id) && !_nameless.Contains(id)).Order();

    private void Know(Guid memberId, string name, string email)
        => _people[memberId] = new Person(name, email ?? string.Empty, VietnameseText.Fold(name), VietnameseText.Fold(email ?? string.Empty));

    private void OnSearchChanged()
    {
        if (_fromDirectory || !_search.IsOpen)
        {
            return;
        }

        foreach (OrganizationMemberSnapshot found in _search.Results)
        {
            this.Know(found.MemberId, found.DisplayName, found.Email);
        }

        this.Rebuild();
        this.Changed?.Invoke();
    }

    private void TakeDirectory(IReadOnlyList<AdminMemberSnapshot> dir)
    {
        _directory = [.. dir
            .Where(static m => m.Status != MemberStatus.Disabled)
            .Select(static m => (Member: m, Key: VietnameseText.Fold(m.DisplayName)))
            .OrderBy(static t => t.Key, StringComparer.Ordinal)
            .Select(static t => t.Member)];
        _foldedNames = new string[_directory.Count];
        _foldedEmails = new string[_directory.Count];
        for (int i = 0; i < _directory.Count; i++)
        {
            _foldedNames[i] = VietnameseText.Fold(_directory[i].DisplayName);
            _foldedEmails[i] = VietnameseText.Fold(_directory[i].Email);
        }
    }

    // The name is an addition to the page: a refused or failed list leaves the general heading and shows no error.
    private async Task LoadNameAsync(IOrganizationUnitSocketClient client, CancellationToken ct)
    {
        long ticket = _nameLoads.Begin();
        string? name = null;
        try
        {
            (OpStatus status, OrganizationUnitWire[] units) = await client.ListOrganizationUnitsAsync(ct).ConfigureAwait(false);
            if (status == OpStatus.Ok)
            {
                name = units.FirstOrDefault(u => u.UnitId == _unitId)?.Name;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
        }

        if (_nameLoads.IsCurrent(ticket))
        {
            this.UnitName = name;
        }
    }

    private void Rebuild()
    {
        if (!_fromDirectory)
        {
            this.RebuildWithoutDirectory();
            return;
        }

        List<MemberRow> assigned = [];
        List<MemberRow> candidates = [];
        for (int i = 0; i < _directory.Count; i++)
        {
            AdminMemberSnapshot m = _directory[i];
            bool selected = _selected.Contains(m.MemberId);
            if (!Matches(_foldedNames[i], _foldedEmails[i], selected ? _foldedQuery : _foldedPickerQuery))
            {
                continue;
            }

            MemberRow row = new(m.MemberId, m.DisplayName, m.Email, m.Status, m.RoleSlugs, m.LastSeenAtUnixMs, m.ActiveSessionCount);
            (selected ? assigned : candidates).Add(row);
        }

        _assigned = assigned;
        _candidates = candidates;
    }

    // Every assigned id gets a row, named or not; a text hides only the rows it cannot be compared with or does not match.
    private void RebuildWithoutDirectory()
    {
        _assigned = [.. _selected
            .Select(id => (Id: id, Person: _people.GetValueOrDefault(id)))
            .Where(t => Matches(t.Person?.FoldedName ?? string.Empty, t.Person?.FoldedEmail ?? string.Empty, _foldedQuery))
            .OrderBy(static t => t.Person is null)
            .ThenBy(static t => t.Person?.FoldedName, StringComparer.Ordinal)
            .ThenBy(static t => t.Id)
            .Select(static t => Row(t.Id, t.Person))];

        // Who was just removed comes first, so that it can be taken back; the rest is what the server found.
        List<MemberRow> candidates = [.. _original
            .Where(id => !_selected.Contains(id))
            .Select(id => (Id: id, Person: _people.GetValueOrDefault(id)))
            .Where(t => Matches(t.Person?.FoldedName ?? string.Empty, t.Person?.FoldedEmail ?? string.Empty, _foldedPickerQuery))
            .OrderBy(static t => t.Person?.FoldedName, StringComparer.Ordinal)
            .ThenBy(static t => t.Id)
            .Select(static t => Row(t.Id, t.Person))];
        candidates.AddRange(_search.Results
            .Where(m => !_selected.Contains(m.MemberId) && !_original.Contains(m.MemberId))
            .Select(static m => new MemberRow(m.MemberId, m.DisplayName, m.Email, null, [], 0, 0)));
        _candidates = candidates;
    }

    private static bool Matches(string foldedName, string foldedEmail, string foldedQuery)
        => VietnameseText.ContainsPrefolded(foldedName, foldedQuery) || VietnameseText.ContainsPrefolded(foldedEmail, foldedQuery);

    private static MemberRow Row(Guid memberId, Person? person)
        => new(memberId, person?.Name ?? string.Empty, person?.Email ?? string.Empty, null, [], 0, 0);

    private sealed record Person(string Name, string Email, string FoldedName, string FoldedEmail);
}
