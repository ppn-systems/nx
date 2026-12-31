// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession : IOrganizationProfileWorkspaceSession
{
    private const string OrganizationSettingsManage = "organization.settings.manage";

    private volatile bool _canManageOrganizationProfile;

    /// <inheritdoc />
    public event Action? OrganizationProfileChanged;

    /// <inheritdoc />
    public bool CanManageOrganizationProfile => _canManageOrganizationProfile;

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadOrganizationLogoAsync(PickedMediaFile file, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => _objectTransfer.UploadAndCommitAsync(StorageObjectPurpose.OrganizationLogo, Guid.Empty, file, ct),
            static status => (status, Guid.Empty));

    /// <inheritdoc />
    public Task<OpStatus> SetOrganizationLogoAsync(Guid objectId, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => _socket.Settings.SetOrganizationLogoAsync(objectId, ct),
            static status => status);

    private static bool GrantsOrganizationSettings(IEnumerable<string> nodes)
    {
        foreach (string node in nodes)
        {
            if (string.Equals(node, OrganizationSettingsManage, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void OnOrganizationProfilePush(string name, Guid logoObjectId)
    {
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        this.Account = this.Account with { OrganizationName = name, OrganizationLogoObjectId = logoObjectId };
        _ = this.StoreOrganizationProfileAsync(name, logoObjectId);
        this.OrganizationProfileChanged?.Invoke();
    }

    // So that the next start shows it before the connection is up.
    private async Task StoreOrganizationProfileAsync(string name, Guid logoObjectId)
    {
        try
        {
            if (_lifecycle is { } lifecycle)
            {
                await lifecycle.UpdateOrganizationAsync(name, logoObjectId).ConfigureAwait(false);
            }
        }
        catch (ObjectDisposedException)
        {
            // The session closed meanwhile; the next sign-in or restore brings the values again.
        }
    }
}
