// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    private OmnichannelPermissionSet _channelPermissions = OmnichannelPermissionSet.Empty;

    /// <inheritdoc />
    public event Action<OmnichannelPermissionSet>? OmnichannelPermissionsChanged;

    /// <inheritdoc />
    public OmnichannelPermissionSet OmnichannelPermissions => Volatile.Read(ref _channelPermissions);

    private void OnMemberPermissionsPush(string[] nodes)
    {
        bool manages = GrantsOrganizationSettings(nodes);
        if (manages != _canManageOrganizationProfile)
        {
            _canManageOrganizationProfile = manages;
            this.OrganizationProfileChanged?.Invoke();
        }

        OmnichannelPermissionSet next = OmnichannelPermissionSet.Create(nodes);
        OmnichannelPermissionSet previous = Interlocked.Exchange(ref _channelPermissions, next);
        if (!previous.HasSameGrantsAs(next))
        {
            this.OmnichannelPermissionsChanged?.Invoke(next);
        }

        // Also for unchanged grants: an empty set the server sends is not the empty one held before it sent any.
        this.ApplyCustomerAccess(next);
    }
}
