// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Web.ViewModels.Session;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the <c>/roles</c> page: role list, create/edit dialog and delete confirmation.
/// </summary>
public sealed class RolesScreen
{
    private readonly LoadSequence _loads = new();
    private readonly Func<IIdentitySocketClient?> _client;
    private readonly Func<string, bool> _can;
    private List<OrganizationRoleDefinitionWire> _roles = [];

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live identity client.</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    public RolesScreen(Func<IIdentitySocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets the roles of the organization.</summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> Roles => _roles;

    /// <summary>Gets the permission checklist: the sorted union of all permission strings in <see cref="Roles"/>, grouped by prefix.</summary>
    public IReadOnlyList<PermissionGroup> PermissionCatalog { get; private set; } = [];

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the create/edit/delete buttons are shown.</summary>
    public bool CanManage => _can(AdminPermissions.RoleManage);

    /// <summary>Gets the open role editor draft, or null.</summary>
    public RoleDraft? Draft { get; private set; }

    /// <summary>Gets the localization key of the last editor error, or null.</summary>
    public string? EditorErrorKey { get; private set; }

    /// <summary>Gets the slug awaiting delete confirmation, or null.</summary>
    public string? PendingDeleteSlug { get; private set; }

    /// <summary>Gets the localization key of the last delete error, or null.</summary>
    public string? DeleteErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets a value indicating whether a dialog with typed input is open (defers silent updates).</summary>
    public bool HasOpenDialog => this.Draft is not null;

    /// <summary>Returns whether <paramref name="role"/> is a built-in role that cannot be edited or deleted.</summary>
    public static bool IsReadOnly(OrganizationRoleDefinitionWire role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return role.IsSystem;
    }

    /// <summary>Loads the roles.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        long ticket = _loads.Begin();
        this.IsLoading = true;
        this.ListErrorKey = null;
        try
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
            }
            else
            {
                this.ListErrorKey = ScreenErrors.ForStatus(status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            if (_loads.IsCurrent(ticket))
            {
                this.ListErrorKey = ScreenErrors.Network;
            }
        }
        finally
        {
            // The newest load owns the flag; a superseded one is dropped silently.
            if (_loads.IsCurrent(ticket))
            {
                this.IsLoading = false;
            }
        }
    }

    /// <summary>Opens the editor for a new custom role.</summary>
    public void OpenCreate()
    {
        this.Draft = new RoleDraft();
        this.EditorErrorKey = null;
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
        };
        foreach (string node in role.Permissions)
        {
            _ = draft.Permissions.Add(node);
        }

        foreach (string slug in role.Inherits)
        {
            _ = draft.Inherits.Add(slug);
        }

        this.Draft = draft;
        this.EditorErrorKey = null;
    }

    /// <summary>Closes the editor.</summary>
    public void CloseEditor() => this.Draft = null;

    /// <summary>Saves the draft with <c>UpsertOrganizationRole</c>; on failure the editor stays open.</summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        RoleDraft? draft = this.Draft;
        if (client is null || draft is null || this.IsBusy)
        {
            return false;
        }

        if (!draft.IsWithinLimits)
        {
            this.EditorErrorKey = ScreenErrors.ForStatus(OpStatus.Invalid);
            return false;
        }

        this.IsBusy = true;
        this.EditorErrorKey = null;
        try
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
                ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.EditorErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            this.Draft = null;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.EditorErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }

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
        this.PendingDeleteSlug = role.Slug;
    }

    /// <summary>Cancels the delete confirmation.</summary>
    public void CancelDelete() => this.PendingDeleteSlug = null;

    /// <summary>Deletes the confirmed role and removes it from the list on success.</summary>
    public async Task<bool> ConfirmDeleteAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        string? slug = this.PendingDeleteSlug;
        if (client is null || slug is null || this.IsBusy)
        {
            return false;
        }

        this.IsBusy = true;
        this.DeleteErrorKey = null;
        try
        {
            OpStatus status = await client.DeleteOrganizationRoleAsync(slug, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.DeleteErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            _ = _roles.RemoveAll(r => string.Equals(r.Slug, slug, StringComparison.Ordinal));
            this.PendingDeleteSlug = null;
            this.RebuildCatalog();
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.DeleteErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    private void RebuildCatalog()
    {
        SortedSet<string> union = new(StringComparer.Ordinal);
        for (int i = 0; i < _roles.Count; i++)
        {
            foreach (string node in _roles[i].Permissions)
            {
                _ = union.Add(node);
            }
        }

        SortedDictionary<string, List<string>> groups = new(StringComparer.Ordinal);
        foreach (string node in union)
        {
            int dot = node.IndexOf('.', StringComparison.Ordinal);
            string prefix = dot < 0 ? node : node[..dot];
            if (!groups.TryGetValue(prefix, out List<string>? list))
            {
                list = [];
                groups[prefix] = list;
            }

            list.Add(node);
        }

        List<PermissionGroup> result = [];
        foreach (KeyValuePair<string, List<string>> group in groups)
        {
            result.Add(new PermissionGroup(group.Key, group.Value));
        }

        this.PermissionCatalog = result;
    }
}
