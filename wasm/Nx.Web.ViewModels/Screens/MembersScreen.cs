// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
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
    private readonly LoadSequence _loads = new();
    private readonly Func<IIdentitySocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly Func<Guid> _selfId;
    private IReadOnlyList<MemberRow> _members = [];
    private string _query = string.Empty;
    private MemberStatus? _statusFilter;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live identity client (changes after a reconnect).</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    /// <param name="selfId">Accessor of the signed-in member id; that member's own row has no lock, edit or reset action.</param>
    public MembersScreen(Func<IIdentitySocketClient?> client, Func<string, bool> can, Func<Guid>? selfId = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
        _selfId = selfId ?? (static () => Guid.Empty);
    }

    /// <summary>Gets the roles a member can be given (empty when the caller cannot read roles).</summary>
    public IReadOnlyList<OrganizationRoleDefinitionWire> Roles { get; private set; } = [];

    /// <summary>Gets the filtered members.</summary>
    public IReadOnlyList<MemberRow> Visible { get; private set; } = [];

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

    /// <summary>Gets or sets the status filter (null shows every status; only meaningful on the administrative list).</summary>
    public MemberStatus? StatusFilter
    {
        get => _statusFilter;
        set
        {
            _statusFilter = value;
            this.ApplyFilter();
        }
    }

    /// <summary>Gets a value indicating whether the table has the status, roles, last seen and devices columns.</summary>
    public bool IsAdminList { get; private set; }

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
    public MemberRow? RolesTarget { get; private set; }

    /// <summary>Gets the role slugs ticked in the roles dialog.</summary>
    public HashSet<string> SelectedRoles { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the localization key of the last roles dialog error, or null.</summary>
    public string? RolesErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a dialog with typed input is open (defers silent updates).</summary>
    public bool HasOpenDialog => this.IsProvisionOpen
        || this.RolesTarget is not null
        || this.LockTarget is not null
        || this.EditTarget is not null
        || this.ResetTarget is not null
        || this.ExportTarget is not null
        || this.EraseTarget is not null;

    /// <summary>Loads members and, when permitted, the role list.</summary>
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
            bool loaded = false;
            if (_can(AdminPermissions.MemberRead))
            {
                // The administrative list also needs member.update or member.disable on the server;
                // any refusal falls back to the basic directory below.
                (OpStatus adminStatus, IReadOnlyList<AdminMemberSnapshot> admins) = await client
                    .ListMembersForAdminAsync(ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (adminStatus == OpStatus.Ok)
                {
                    this.IsAdminList = true;
                    _members = [.. admins.Select(static m => new MemberRow(m.MemberId, m.DisplayName, m.Email, m.Status, m.RoleSlugs, m.LastSeenAtUnixMs, m.ActiveSessionCount))];
                    this.ApplyFilter();
                    loaded = true;
                }
            }

            if (!loaded)
            {
                (OpStatus status, IReadOnlyList<OrganizationMemberSnapshot> members) = await client
                    .ListOrganizationMembersAsync(ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status == OpStatus.Ok)
                {
                    this.IsAdminList = false;
                    _members = [.. members.Select(static m => new MemberRow(m.MemberId, m.DisplayName, m.Email, null, [], 0, 0))];
                    this.ApplyFilter();
                }
                else
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(status);
                }
            }

            if (_can(AdminPermissions.RoleRead))
            {
                (OpStatus roleStatus, OrganizationRoleDefinitionWire[] roles) = await client
                    .ListOrganizationRolesAsync(ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (roleStatus == OpStatus.Ok)
                {
                    this.Roles = roles;
                }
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
                [.. this.Draft.RoleSlugs.Select(RoleGrantWire.Permanent)],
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
    public void OpenRoles(MemberRow member)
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
        MemberRow? target = this.RolesTarget;
        if (client is null || target is null || this.IsBusy)
        {
            return false;
        }

        this.IsBusy = true;
        this.RolesErrorKey = null;
        try
        {
            OpStatus status = await client
                .SetMemberRolesAsync(target.MemberId, [.. this.SelectedRoles.Select(RoleGrantWire.Permanent)], ct)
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

    /// <summary>Gets a value indicating whether the "Thiết bị" action is shown.</summary>
    public bool CanSeeDevices => this.IsAdminList && _can(AdminPermissions.MemberRead);

    /// <summary>Gets the member awaiting lock or unlock confirmation, or null.</summary>
    public MemberRow? LockTarget { get; private set; }

    /// <summary>Gets the localization key of the last lock error, or null.</summary>
    public string? LockErrorKey { get; private set; }

    /// <summary>Opens the lock (or unlock) confirmation for <paramref name="member"/>.</summary>
    public void OpenLock(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.LockErrorKey = null;
        this.LockTarget = member;
    }

    /// <summary>Closes the lock confirmation.</summary>
    public void CloseLock() => this.LockTarget = null;

    /// <summary>Locks the target, or unlocks it when it is already disabled; updates the row on success.</summary>
    public async Task<bool> ConfirmLockAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        MemberRow? target = this.LockTarget;
        if (client is null || target is null || this.IsBusy)
        {
            return false;
        }

        bool disable = target.Status != MemberStatus.Disabled;
        this.IsBusy = true;
        this.LockErrorKey = null;
        try
        {
            OpStatus status = await client.SetMemberDisabledAsync(target.MemberId, disable, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.LockErrorKey = status == OpStatus.Conflict ? "MemberAdmin_Error_LastOwner" : ScreenErrors.ForStatus(status);
                return false;
            }

            this.ReplaceRow(target, target with { Status = disable ? MemberStatus.Disabled : MemberStatus.Active, ActiveSessionCount = disable ? 0 : target.ActiveSessionCount });
            this.LockTarget = null;
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.LockErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>Gets the member whose edit dialog is open, or null.</summary>
    public MemberRow? EditTarget { get; private set; }

    /// <summary>Gets the edit draft.</summary>
    public MemberEditDraft EditDraft { get; private set; } = new();

    /// <summary>Gets the localization key of the last edit error, or null.</summary>
    public string? EditErrorKey { get; private set; }

    /// <summary>Opens the edit dialog prefilled from <paramref name="member"/>.</summary>
    public void OpenEdit(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.EditDraft = new MemberEditDraft { DisplayName = member.DisplayName, Email = member.Email };
        this.EditErrorKey = null;
        this.EditTarget = member;
    }

    /// <summary>Closes the edit dialog.</summary>
    public void CloseEdit()
    {
        this.EditTarget = null;
        this.EditDraft = new MemberEditDraft();
    }

    /// <summary>Saves name and email; a duplicate email shows "Email đã được dùng".</summary>
    public async Task<bool> SubmitEditAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        MemberRow? target = this.EditTarget;
        if (client is null || target is null || this.IsBusy)
        {
            return false;
        }

        this.IsBusy = true;
        this.EditErrorKey = null;
        string name = this.EditDraft.DisplayName.Trim();
        string email = this.EditDraft.Email.Trim();
        try
        {
            OpStatus status = await client.UpdateMemberByAdminAsync(target.MemberId, name, email, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.EditErrorKey = status == OpStatus.Conflict ? "MemberAdmin_Error_EmailInUse" : ScreenErrors.ForStatus(status);
                return false;
            }

            this.ReplaceRow(target, target with { DisplayName = name, Email = email });
            this.CloseEdit();
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.EditErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>Gets the member whose password reset dialog is open, or null.</summary>
    public MemberRow? ResetTarget { get; private set; }

    /// <summary>Gets or sets the new password typed in the reset dialog; cleared right after the request.</summary>
    public string ResetPassword { get; set; } = string.Empty;

    /// <summary>Gets or sets the repeated new password; cleared right after the request.</summary>
    public string ResetPasswordRepeat { get; set; } = string.Empty;

    /// <summary>Gets the localization key of the last reset error, or null.</summary>
    public string? ResetErrorKey { get; private set; }

    /// <summary>Opens the reset dialog with empty fields.</summary>
    public void OpenReset(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.ResetPassword = string.Empty;
        this.ResetPasswordRepeat = string.Empty;
        this.ResetErrorKey = null;
        this.ResetTarget = member;
    }

    /// <summary>Closes the reset dialog and drops the typed passwords.</summary>
    public void CloseReset()
    {
        this.ResetTarget = null;
        this.ResetPassword = string.Empty;
        this.ResetPasswordRepeat = string.Empty;
    }

    /// <summary>Sends the new password; both fields must match and are cleared after the call.</summary>
    public async Task<bool> SubmitResetAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        MemberRow? target = this.ResetTarget;
        if (client is null || target is null || this.IsBusy)
        {
            return false;
        }

        this.ResetErrorKey = null;
        if (this.ResetPassword.Length == 0 || !string.Equals(this.ResetPassword, this.ResetPasswordRepeat, StringComparison.Ordinal))
        {
            this.ResetErrorKey = "MemberAdmin_Error_Mismatch";
            return false;
        }

        this.IsBusy = true;
        string password = this.ResetPassword;
        this.ResetPassword = string.Empty;
        this.ResetPasswordRepeat = string.Empty;
        try
        {
            OpStatus status = await client.ResetMemberPasswordAsync(target.MemberId, password, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ResetErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            this.ResetTarget = null;
            this.ReplaceRow(target, target with { ActiveSessionCount = 0 });
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ResetErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }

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

    /// <summary>Gets the member whose export dialog is open, or null.</summary>
    public MemberRow? ExportTarget { get; private set; }

    /// <summary>Gets the localization key of the last export error, or null.</summary>
    public string? ExportErrorKey { get; private set; }

    /// <summary>Opens the export dialog.</summary>
    public void OpenExport(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.ExportErrorKey = null;
        this.ExportTarget = member;
    }

    /// <summary>Closes the export dialog.</summary>
    public void CloseExport() => this.ExportTarget = null;

    /// <summary>Queues a data export for the target member.</summary>
    public async Task<bool> ConfirmExportAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        MemberRow? target = this.ExportTarget;
        if (client is null || target is null || this.IsBusy)
        {
            return false;
        }

        this.IsBusy = true;
        this.ExportErrorKey = null;
        try
        {
            (OpStatus status, _) = await client
                .CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, target.MemberId, Guid.Empty, string.Empty, ct)
                .ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ExportErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            this.ExportTarget = null;
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ExportErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <summary>Gets the member whose erase dialog is open, or null.</summary>
    public MemberRow? EraseTarget { get; private set; }

    /// <summary>Gets the typed-confirmation draft of the erase dialog.</summary>
    public EraseMemberDraft EraseDraft { get; private set; } = new(string.Empty);

    /// <summary>Gets the localization key of the last erase error, or null.</summary>
    public string? EraseErrorKey { get; private set; }

    /// <summary>Opens the erase dialog; the admin must type the member's e-mail (or name when there is none).</summary>
    public void OpenErase(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.EraseDraft = new EraseMemberDraft(member.Email.Length > 0 ? member.Email : member.DisplayName);
        this.EraseErrorKey = null;
        this.EraseTarget = member;
    }

    /// <summary>Closes the erase dialog and drops the typed text.</summary>
    public void CloseErase()
    {
        this.EraseTarget = null;
        this.EraseDraft.Clear();
        this.EraseDraft = new EraseMemberDraft(string.Empty);
    }

    /// <summary>Queues the irreversible erasure. The typed confirmation is cleared right after the call, whatever the outcome.</summary>
    public async Task<bool> ConfirmEraseAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _client();
        MemberRow? target = this.EraseTarget;
        if (client is null || target is null || this.IsBusy || !this.EraseDraft.IsConfirmed)
        {
            return false;
        }

        this.IsBusy = true;
        this.EraseErrorKey = null;
        string confirmation = this.EraseDraft.Confirmation.Trim();
        try
        {
            (OpStatus status, _) = await client
                .CreateDataSubjectRequestAsync(DataSubjectRequestKind.MemberErasure, target.MemberId, Guid.Empty, confirmation, ct)
                .ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.EraseErrorKey = status == OpStatus.Conflict ? "Dsr_Erase_Blocked_LegalHold" : ScreenErrors.ForStatus(status);
                return false;
            }

            this.CloseErase();
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.EraseErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.EraseDraft.Clear();
            this.IsBusy = false;
        }
    }

    private bool IsLastOwner(MemberRow member)
    {
        if (!member.RoleSlugs.Contains("owner", StringComparer.Ordinal) || member.Status == MemberStatus.Disabled)
        {
            return false;
        }

        return _members.Count(static m => m.Status != MemberStatus.Disabled && m.RoleSlugs.Contains("owner", StringComparer.Ordinal)) <= 1;
    }

    private void ReplaceRow(MemberRow old, MemberRow replacement)
    {
        List<MemberRow> rows = [.. _members];
        int index = rows.FindIndex(r => r.MemberId == old.MemberId);
        if (index >= 0)
        {
            rows[index] = replacement;
            _members = rows;
            this.ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        List<MemberRow> result = [];
        for (int i = 0; i < _members.Count; i++)
        {
            MemberRow member = _members[i];
            if (_statusFilter is not null && member.Status != _statusFilter)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(_query)
                || VietnameseText.ContainsFolded(member.DisplayName, _query)
                || VietnameseText.ContainsFolded(member.Email, _query))
            {
                result.Add(member);
            }
        }

        this.Visible = result;
    }
}
