// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Units;
using Nx.Socket.Identity.Abstractions;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>State of the <c>/units</c> page: unit list, kind filter, create/rename dialog and delete confirmation.</summary>
public sealed class OrganizationUnitsScreen
{
    private readonly LoadSequence _loads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IOrganizationUnitSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private List<OrganizationUnitRow> _all = [];
    private IReadOnlyList<OrganizationUnitRow> _ordered = [];
    private OrganizationUnitKind _kindFilter = OrganizationUnitKind.None;

    /// <summary>Initializes the screen.</summary>
    public OrganizationUnitsScreen(Func<IOrganizationUnitSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets the units passing <see cref="KindFilter"/>, ordered by kind then name.</summary>
    public IReadOnlyList<OrganizationUnitRow> Units => _ordered;

    /// <summary>Gets or sets the kind filter; <see cref="OrganizationUnitKind.None"/> shows all.</summary>
    public OrganizationUnitKind KindFilter
    {
        get => _kindFilter;
        set
        {
            _kindFilter = value;
            this.Rebuild();
        }
    }

    /// <summary>Gets the text of an empty table: no unit of one kind is not an organization without units.</summary>
    public string EmptyKey => _kindFilter == OrganizationUnitKind.None ? "Units_Empty" : "Units_NoMatch";

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether the list arrived at least once.</summary>
    public bool HasLoaded { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the manage buttons are shown.</summary>
    public bool CanManage => _can(AdminPermissions.UnitManage);

    /// <summary>Gets the open create/rename draft, or null.</summary>
    public OrganizationUnitDraft? Draft { get; private set; }

    /// <summary>Gets the localization key of the last editor error, or null.</summary>
    public string? EditorErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="EditorErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets the unit awaiting delete confirmation, or null.</summary>
    public OrganizationUnitRow? PendingDelete { get; private set; }

    /// <summary>Gets the localization key of the last delete error, or null.</summary>
    public string? DeleteErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether a dialog with typed input is open (defers silent updates).</summary>
    public bool HasOpenDialog => this.Draft is not null;

    /// <summary>Loads the units.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IOrganizationUnitSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                (OpStatus status, OrganizationUnitWire[] units) = await client.ListOrganizationUnitsAsync(ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status == OpStatus.Ok)
                {
                    List<OrganizationUnitRow> rows = new(units.Length);
                    foreach (OrganizationUnitWire u in units)
                    {
                        rows.Add(new OrganizationUnitRow(u.UnitId, u.Kind, u.Name, u.MemberCount));
                    }

                    _all = rows;
                    this.HasLoaded = true;
                    this.Rebuild();
                }
                else
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(status);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opens the editor for a new unit.</summary>
    public void OpenCreate()
    {
        this.Draft = new OrganizationUnitDraft { Kind = this.KindFilter == OrganizationUnitKind.None ? OrganizationUnitKind.Class : this.KindFilter };
        this.EditorErrorKey = null;
    }

    /// <summary>Opens the editor to rename <paramref name="row"/>; the kind is read-only.</summary>
    public void OpenEdit(OrganizationUnitRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.Draft = new OrganizationUnitDraft { UnitId = row.UnitId, Kind = row.Kind, Name = row.Name, IsEdit = true };
        this.EditorErrorKey = null;
    }

    /// <summary>Closes the editor.</summary>
    public void CloseEditor() => this.Draft = null;

    /// <summary>Saves the draft; on failure the editor stays open.</summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        IOrganizationUnitSocketClient? client = _client();
        OrganizationUnitDraft? draft = this.Draft;
        if (client is null || draft is null || this.IsBusy)
        {
            return false;
        }

        string name = draft.Name.Trim();
        if (name.Length == 0)
        {
            this.EditorErrorKey = "Units_Error_NameRequired";
            this.FieldInError = FormField.Name;
            return false;
        }

        OpStatus? answered = null;
        bool saved = await _command.RunAsync(
            async () =>
            {
                OpStatus status = (await client.UpsertOrganizationUnitAsync(draft.UnitId, draft.Kind, name, ct).ConfigureAwait(false)).Status;
                answered = status;
                return status;
            },
            k => this.EditorErrorKey = k,
            ct,
            static status => status == OpStatus.Conflict ? "Units_Error_NameInUse" : ScreenErrors.ForStatus(status)).ConfigureAwait(false);
        if (!saved)
        {
            this.FieldInError = answered == OpStatus.Conflict ? FormField.Name : FormField.None;
            return false;
        }

        this.Draft = null;
        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Asks for delete confirmation.</summary>
    public void RequestDelete(OrganizationUnitRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.DeleteErrorKey = null;
        this.PendingDelete = row;
    }

    /// <summary>Cancels the delete confirmation.</summary>
    public void CancelDelete() => this.PendingDelete = null;

    /// <summary>Deletes the confirmed unit (its room is archived) and removes it from the list on success.</summary>
    public async Task<bool> ConfirmDeleteAsync(CancellationToken ct = default)
    {
        IOrganizationUnitSocketClient? client = _client();
        OrganizationUnitRow? pending = this.PendingDelete;
        if (client is null || pending is null || this.IsBusy)
        {
            return false;
        }

        if (!await _command.RunAsync(
            () => client.DeleteOrganizationUnitAsync(pending.UnitId, ct),
            k => this.DeleteErrorKey = k,
            ct).ConfigureAwait(false))
        {
            return false;
        }

        _ = _all.RemoveAll(r => r.UnitId == pending.UnitId);
        this.Rebuild();
        this.PendingDelete = null;
        return true;
    }

    private void Rebuild()
    {
        List<KeyValuePair<string, OrganizationUnitRow>> keyed = new(_all.Count);
        foreach (OrganizationUnitRow row in _all)
        {
            if (_kindFilter == OrganizationUnitKind.None || row.Kind == _kindFilter)
            {
                keyed.Add(new KeyValuePair<string, OrganizationUnitRow>(VietnameseText.Fold(row.Name), row));
            }
        }

        keyed.Sort(static (a, b) =>
        {
            int byKind = a.Value.Kind.CompareTo(b.Value.Kind);
            return byKind != 0 ? byKind : string.Compare(a.Key, b.Key, StringComparison.Ordinal);
        });

        OrganizationUnitRow[] ordered = new OrganizationUnitRow[keyed.Count];
        for (int i = 0; i < ordered.Length; i++)
        {
            ordered[i] = keyed[i].Value;
        }

        _ordered = ordered;
    }

}

/// <summary>Editor draft of a unit.</summary>
public sealed class OrganizationUnitDraft
{
    /// <summary>Gets or sets the unit id; empty for a new unit.</summary>
    public Guid UnitId { get; set; }

    /// <summary>Gets or sets the kind (read-only when <see cref="IsEdit"/>).</summary>
    public OrganizationUnitKind Kind { get; set; } = OrganizationUnitKind.Class;

    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether an existing unit is edited.</summary>
    public bool IsEdit { get; set; }
}
