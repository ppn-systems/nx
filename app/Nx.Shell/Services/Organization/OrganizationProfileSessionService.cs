// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Storage;
using Nx.Socket.Identity.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.Shell.Services.Organization;

/// <summary>The organization's logo over the socket, and who may change its name and logo.</summary>
internal sealed class OrganizationProfileSessionService : IOrganizationProfileWorkspaceSession
{
    private const string OrganizationSettingsManage = "organization.settings.manage";

    private readonly IOrganizationSettingsSocketClient _settings;
    private readonly WorkspaceObjectTransferService _objectTransfer;
    private volatile bool _canManage;

    public OrganizationProfileSessionService(
        IOrganizationSettingsSocketClient settings,
        WorkspaceObjectTransferService objectTransfer,
        IEnumerable<string> permissions)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(objectTransfer);
        ArgumentNullException.ThrowIfNull(permissions);
        _settings = settings;
        _objectTransfer = objectTransfer;
        _canManage = Grants(permissions);
    }

    public event Action? OrganizationProfileChanged;

    public bool CanManageOrganizationProfile => _canManage;

    public Task<(OpStatus Status, Guid ObjectId)> UploadOrganizationLogoAsync(PickedMediaFile file, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => _objectTransfer.UploadAndCommitAsync(StorageObjectPurpose.OrganizationLogo, Guid.Empty, file, ct),
            static status => (status, Guid.Empty));

    public Task<OpStatus> SetOrganizationLogoAsync(Guid objectId, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => _settings.SetOrganizationLogoAsync(objectId, ct),
            static status => status);

    /// <summary>Takes the permissions the server sent and says that the profile may differ.</summary>
    public void Apply(IEnumerable<string> permissions)
    {
        _canManage = Grants(permissions);
        this.RaiseChanged();
    }

    public void RaiseChanged() => this.OrganizationProfileChanged?.Invoke();

    private static bool Grants(IEnumerable<string> permissions)
    {
        foreach (string node in permissions)
        {
            if (string.Equals(node, OrganizationSettingsManage, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
