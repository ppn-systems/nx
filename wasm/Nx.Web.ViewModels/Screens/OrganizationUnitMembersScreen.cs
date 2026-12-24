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
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens;

/// <summary>State of the <c>/units/{id}</c> page: assigned members, add picker and one full-list Save.</summary>
public sealed class OrganizationUnitMembersScreen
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
    }

    /// <summary>Raised when the member lists are settled, so the page can show them while the name is still on its way.</summary>
    public event Action? Changed;

    /// <summary>Gets the name of the unit, or null while it is not known.</summary>
    public string? UnitName { get; private set; }

    /// <summary>Gets or sets the search text applied to both lists.</summary>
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

    /// <summary>Gets a value indicating whether the page is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last load error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets the localization key of the last save error, or null.</summary>
    public string? SaveErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether the manage buttons are shown.</summary>
    public bool CanManage => _can(AdminPermissions.UnitManage);

    /// <summary>Gets the counts of the last successful save, or null.</summary>
    public (int Added, int Removed)? LastResult { get; private set; }

    /// <summary>Gets a value indicating whether the selection differs from the loaded state.</summary>
    public bool IsDirty => !_selected.SetEquals(_original);

    /// <summary>Gets a value indicating whether the selection can be saved (dirty and within the wire cap; enables Save).</summary>
    public bool CanSave => this.IsDirty && _selected.Count <= SetOrganizationUnitMembers.MaxMemberIds;

    /// <summary>Gets a value indicating whether another member can still be selected.</summary>
    public bool CanAddMore => _selected.Count < SetOrganizationUnitMembers.MaxMemberIds;

    /// <summary>Gets a value indicating whether unsaved edits exist (defers silent updates).</summary>
    public bool HasOpenDialog => this.IsDirty;

    /// <summary>Gets the selected members matching <see cref="Query"/>, by name.</summary>
    public IReadOnlyList<MemberRow> Assigned => _assigned;

    /// <summary>Gets the not-yet-selected active members matching <see cref="Query"/>, by name.</summary>
    public IReadOnlyList<MemberRow> Candidates => _candidates;

    /// <summary>Gets the text of an empty list of selected members.</summary>
    public string AssignedEmptyKey => _foldedQuery.Length > 0 ? "Members_NoMatch" : "UnitMembers_NoneAssigned";

    /// <summary>Gets the text of an empty list of members still to add.</summary>
    public string CandidatesEmptyKey => _foldedQuery.Length > 0 ? "Members_NoMatch" : "UnitMembers_NoCandidates";

    /// <summary>Loads the current assignment, the member directory and the unit's name.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IOrganizationUnitSocketClient? units = _units();
        IMemberSocketClient? identity = _identity();
        if (units is null || identity is null)
        {
            return;
        }

        Task name = this.LoadNameAsync(units, ct);
        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                (OpStatus status, Guid[] ids) = await units.ListOrganizationUnitMembersAsync(_unitId, ct).ConfigureAwait(false);
                (OpStatus dirStatus, IReadOnlyList<AdminMemberSnapshot> dir) = await identity.ListMembersForAdminAsync(ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status != OpStatus.Ok)
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(status);
                }
                else if (dirStatus != OpStatus.Ok)
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(dirStatus);
                }
                else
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

                    _original.Clear();
                    _selected.Clear();
                    foreach (Guid id in ids)
                    {
                        _ = _original.Add(id);
                        _ = _selected.Add(id);
                    }

                    this.Rebuild();
                }
            },
            ct).ConfigureAwait(false);
        this.Changed?.Invoke();
        await name.ConfigureAwait(false);
    }

    /// <summary>Adds a member to the pending selection.</summary>
    public void Add(Guid memberId)
    {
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
        this.LastResult = null;
        if (_selected.Remove(memberId))
        {
            this.Rebuild();
        }
    }

    /// <summary>Sends the complete selection in one <c>SetOrganizationUnitMembers</c>.</summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        IOrganizationUnitSocketClient? client = _units();
        if (client is null || this.IsBusy || !this.CanSave)
        {
            return false;
        }

        int added = 0;
        int removed = 0;
        bool saved = await _command.RunAsync(
            async () =>
            {
                (OpStatus status, added, removed) = await client
                    .SetOrganizationUnitMembersAsync(_unitId, [.. _selected], ct).ConfigureAwait(false);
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
        foreach (Guid id in _selected)
        {
            _ = _original.Add(id);
        }

        this.LastResult = (added, removed);
        return true;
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
        List<MemberRow> assigned = [];
        List<MemberRow> candidates = [];
        for (int i = 0; i < _directory.Count; i++)
        {
            if (!VietnameseText.ContainsPrefolded(_foldedNames[i], _foldedQuery) && !VietnameseText.ContainsPrefolded(_foldedEmails[i], _foldedQuery))
            {
                continue;
            }

            AdminMemberSnapshot m = _directory[i];
            MemberRow row = new(m.MemberId, m.DisplayName, m.Email, m.Status, m.RoleSlugs, m.LastSeenAtUnixMs, m.ActiveSessionCount);
            if (_selected.Contains(m.MemberId))
            {
                assigned.Add(row);
            }
            else
            {
                candidates.Add(row);
            }
        }

        _assigned = assigned;
        _candidates = candidates;
    }
}
