// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the <c>/members</c> page: directory with accent-insensitive filter, provisioning dialog and role assignment dialog.
/// </summary>
public sealed class MembersScreen
{
    private readonly Func<IIdentitySocketClient?> _client;
    private readonly Func<string, bool> _can;
    private IReadOnlyList<OrganizationMemberSnapshot> _members = [];
    private string _query = string.Empty;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live identity client (changes after a reconnect).</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    public MembersScreen(Func<IIdentitySocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets the roles a member can be given (empty when the caller cannot read roles).</summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> Roles { get; private set; } = [];

    /// <summary>Gets the filtered members.</summary>
    public IReadOnlyList<OrganizationMemberSnapshot> Visible { get; private set; } = [];

    /// <summary>Gets or sets the filter text; accents and case are ignored.</summary>
    public string Query
    {
        get => _query;
        set
        {
            _query = value ?? string.Empty;
            this.ApplyFilter();
        }
    }

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the "Thêm thành viên" button is shown.</summary>
    public bool CanProvision => _can(AdminPermissions.MemberCreate);

    /// <summary>Gets a value indicating whether the "Vai trò" button is shown.</summary>
    public bool CanAssignRoles => _can(AdminPermissions.RoleAssign);

    /// <summary>Gets a value indicating whether the provisioning dialog is open.</summary>
    public bool IsProvisionOpen { get; private set; }

    /// <summary>Gets the provisioning draft.</summary>
    public ProvisionDraft Draft { get; private set; } = new();

    /// <summary>Gets the localization key of the last provisioning error, or null.</summary>
    public string? ProvisionErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a dialog request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the member whose roles dialog is open, or null.</summary>
    public OrganizationMemberSnapshot? RolesTarget { get; private set; }

    /// <summary>Gets the role slugs ticked in the roles dialog.</summary>
    public HashSet<string> SelectedRoles { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the localization key of the last roles dialog error, or null.</summary>
    public string? RolesErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a dialog with typed input is open (defers silent updates).</summary>
    public bool HasOpenDialog => this.IsProvisionOpen || this.RolesTarget is not null;

    /// <summary>Loads members and, when permitted, the role list.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        this.IsLoading = true;
        this.ListErrorKey = null;
        try
        {
            (OpStatus status, IReadOnlyList<OrganizationMemberSnapshot> members) = await client
                .ListOrganizationMembersAsync(ct).ConfigureAwait(false);
            if (status == OpStatus.Ok)
            {
                _members = members;
                this.ApplyFilter();
            }
            else
            {
                this.ListErrorKey = ScreenErrors.ForStatus(status);
            }

            if (_can(AdminPermissions.RoleRead))
            {
                (OpStatus roleStatus, OrganizationRoleDefinitionWire[] roles) = await client
                    .ListOrganizationRolesAsync(ct).ConfigureAwait(false);
                if (roleStatus == OpStatus.Ok)
                {
                    this.Roles = roles;
                }
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ListErrorKey = ScreenErrors.Network;
        }
        finally
        {
            this.IsLoading = false;
        }
    }

    /// <summary>Opens the provisioning dialog with a fresh draft (must-change default on).</summary>
    public void OpenProvision()
    {
        this.Draft = new ProvisionDraft();
        this.ProvisionErrorKey = null;
        this.IsProvisionOpen = true;
    }

    /// <summary>Closes the provisioning dialog and drops the draft (including the typed password).</summary>
    public void CloseProvision()
    {
        this.IsProvisionOpen = false;
        this.Draft = new ProvisionDraft();
    }

    /// <summary>Submits the provisioning dialog; on failure the dialog stays open with an error.</summary>
    public async Task<bool> SubmitProvisionAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        if (client is null || this.IsBusy)
        {
            return false;
        }

        this.IsBusy = true;
        this.ProvisionErrorKey = null;
        string password = this.Draft.InitialPassword;
        this.Draft.InitialPassword = string.Empty;
        try
        {
            (OpStatus status, _) = await client.ProvisionMemberAsync(
                this.Draft.Email.Trim(),
                this.Draft.DisplayName.Trim(),
                password,
                this.Draft.MustChangePassword,
                [.. this.Draft.RoleSlugs],
                null,
                ct).ConfigureAwait(false);

            if (status != OpStatus.Ok)
            {
                this.ProvisionErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            this.CloseProvision();
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ProvisionErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }

        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Opens the roles dialog for <paramref name="member"/>. The server does not return current roles, so it starts empty.</summary>
    public void OpenRoles(OrganizationMemberSnapshot member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.SelectedRoles.Clear();
        this.RolesErrorKey = null;
        this.RolesTarget = member;
    }

    /// <summary>Closes the roles dialog.</summary>
    public void CloseRoles()
    {
        this.RolesTarget = null;
        this.SelectedRoles.Clear();
    }

    /// <summary>Replaces the target member's roles with the ticked ones.</summary>
    public async Task<bool> SubmitRolesAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        OrganizationMemberSnapshot? target = this.RolesTarget;
        if (client is null || target is null || this.IsBusy)
        {
            return false;
        }

        this.IsBusy = true;
        this.RolesErrorKey = null;
        try
        {
            OpStatus status = await client
                .SetMemberRolesAsync(target.MemberId, [.. this.SelectedRoles], null, ct)
                .ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.RolesErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            this.CloseRoles();
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.RolesErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    private void ApplyFilter()
    {
        if (string.IsNullOrWhiteSpace(_query))
        {
            this.Visible = _members;
            return;
        }

        List<OrganizationMemberSnapshot> result = [];
        for (int i = 0; i < _members.Count; i++)
        {
            OrganizationMemberSnapshot member = _members[i];
            if (VietnameseText.ContainsFolded(member.DisplayName, _query)
                || VietnameseText.ContainsFolded(member.Email, _query))
            {
                result.Add(member);
            }
        }

        this.Visible = result;
    }
}
