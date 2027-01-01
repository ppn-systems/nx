// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    /// <inheritdoc />
    public event Action? OrganizationProfileChanged;

    /// <inheritdoc />
    public bool CanManageOrganizationProfile => this.Account.EffectivePermissions.Contains("organization.settings.manage");

    /// <summary>Changes the fake organization's name, as another administrator would.</summary>
    public void RenameOrganization(string name)
    {
        this.Account = this.Account with { OrganizationName = name };
        this.OrganizationProfileChanged?.Invoke();
    }

    /// <summary>Gives or takes the right to change the organization's name and logo.</summary>
    public void SetCanManageOrganizationProfile(bool canManage)
    {
        HashSet<string> nodes = [.. this.Account.EffectivePermissions];
        _ = canManage ? nodes.Add("organization.settings.manage") : nodes.Remove("organization.settings.manage");
        this.Account = this.Account with { EffectivePermissions = nodes };
        this.OrganizationProfileChanged?.Invoke();
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadOrganizationLogoAsync(PickedMediaFile file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        Guid objectId = Guid.CreateVersion7();
        _objectBytes[objectId] = file.Data;
        return Task.FromResult((OpStatus.Ok, objectId));
    }

    /// <inheritdoc />
    public Task<OpStatus> SetOrganizationLogoAsync(Guid objectId, CancellationToken ct = default)
    {
        this.Account = this.Account with { OrganizationLogoObjectId = objectId };
        this.OrganizationProfileChanged?.Invoke();
        return Task.FromResult(OpStatus.Ok);
    }
}
