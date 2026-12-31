// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Sessions;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession : ISessionConnectionWorkspaceSession, IConnectionCheckWorkspaceSession
{
    private SessionLifecycle? _lifecycle;

    /// <inheritdoc />
    public event Action<WorkspaceConnectionState>? ConnectionStateChanged;

    /// <inheritdoc />
    public event Action? SessionEnded;

    /// <inheritdoc />
    public WorkspaceConnectionState ConnectionState
        => _lifecycle is null ? WorkspaceConnectionState.Connected : Map(_lifecycle.State);

    /// <inheritdoc />
    public bool IsConnectionUnproven => _lifecycle?.IsConnectionUnproven ?? false;

    /// <inheritdoc />
    public void CheckConnectionNow()
    {
        if (_lifecycle?.CheckNow() == true)
        {
            // The store that waits to try again looks again too.
            this.PulseLocalData();
        }
    }

    /// <inheritdoc />
    public Task ForgetTokenAsync(CancellationToken ct = default)
        => _lifecycle?.ForgetTokenAsync() ?? Task.CompletedTask;

    /// <inheritdoc />
    public Task SignOutAsync(CancellationToken ct = default)
    {
        _roomSync.ForgetUnstored();
        _omnichannelRooms.ForgetUnstored();
        return _lifecycle?.SignOutAsync(ct) ?? Task.CompletedTask;
    }

    private static WorkspaceConnectionState Map(SessionState state)
        => state switch
        {
            SessionState.Reconnecting => WorkspaceConnectionState.Reconnecting,
            SessionState.SignedOut => WorkspaceConnectionState.SignedOut,
            SessionState.Connected => WorkspaceConnectionState.Connected,
            SessionState.ServerKeyChanged => WorkspaceConnectionState.ServerKeyChanged,
            _ => WorkspaceConnectionState.Connected,
        };

    private void AttachLifecycle(SessionLifecycle? lifecycle)
    {
        _lifecycle = lifecycle;
        if (lifecycle is null)
        {
            return;
        }

        lifecycle.StateChanged += this.OnLifecycleStateChanged;
        lifecycle.Ended += this.OnLifecycleEnded;
        lifecycle.Authenticated += this.OnLifecycleAuthenticated;
    }

    private void OnLifecycleStateChanged(SessionState state)
    {
        WorkspaceConnectionState mapped = Map(state);
        if (mapped != WorkspaceConnectionState.Connected)
        {
            _memberDirectory.ConnectionLost();
        }
        else
        {
            _channelPolls.OnReconnected();
        }

        this.PulseLocalData();
        this.ConnectionStateChanged?.Invoke(mapped);
    }

    private void OnLifecycleEnded(SessionEndReason reason) => this.SessionEnded?.Invoke();

    /// <inheritdoc />
    public event Action<bool>? OrganizationAdminChanged;

    private void OnLifecycleAuthenticated(SessionPrincipal principal)
    {
        bool previousOrganizationAdmin = this.Account.IsOrganizationAdmin;
        this.Account = this.Account with
        {
            DisplayName = principal.DisplayName,
            EffectivePermissions = new HashSet<string>(principal.EffectivePermissions, StringComparer.OrdinalIgnoreCase),
            IsOrganizationAdmin = principal.IsOrganizationAdmin,
        };
        if (!string.IsNullOrEmpty(principal.OrganizationName))
        {
            this.Account = this.Account with
            {
                OrganizationName = principal.OrganizationName,
                OrganizationLogoObjectId = principal.OrganizationLogoObjectId,
            };
        }

        _canManageOrganizationProfile = GrantsOrganizationSettings(principal.EffectivePermissions);
        this.OrganizationProfileChanged?.Invoke();

        // What started, ended or was closed on another device while this one was away.
        this.OnAnnouncementsPush();
        if (previousOrganizationAdmin != principal.IsOrganizationAdmin)
        {
            this.OrganizationAdminChanged?.Invoke(principal.IsOrganizationAdmin);
        }

        this.OnMemberPermissionsPush([.. principal.EffectivePermissions]);

        this.PulseLocalData();

        // The password was changed elsewhere, or the reply to this device's own change was lost.
        if (_lifecycle is { MustChangePassword: false })
        {
            this.EndPasswordChangeRequirement();
        }
    }

    private void OnOrganizationAdminPush(bool isOrganizationAdmin)
    {
        if (this.Account.IsOrganizationAdmin == isOrganizationAdmin)
        {
            return;
        }

        this.Account = this.Account with { IsOrganizationAdmin = isOrganizationAdmin };
        this.OrganizationAdminChanged?.Invoke(isOrganizationAdmin);
    }

    private async ValueTask DetachLifecycleAsync()
    {
        SessionLifecycle? lifecycle = _lifecycle;
        if (lifecycle is null)
        {
            return;
        }

        lifecycle.StateChanged -= this.OnLifecycleStateChanged;
        lifecycle.Ended -= this.OnLifecycleEnded;
        lifecycle.Authenticated -= this.OnLifecycleAuthenticated;
        await lifecycle.DisposeAsync().ConfigureAwait(false);
    }
}
