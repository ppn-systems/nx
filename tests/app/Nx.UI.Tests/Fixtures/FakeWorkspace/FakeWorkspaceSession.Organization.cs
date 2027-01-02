// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    /// <summary>Changes the fake organization's name, as another administrator would.</summary>
    public void RenameOrganization(string name)
    {
        this.Account = this.Account with { OrganizationName = name };
        this.ProfileOfOrganization.RaiseChanged();
    }

    /// <summary>Gives or takes the right to change the organization's name and logo.</summary>
    public void SetCanManageOrganizationProfile(bool canManage)
    {
        HashSet<string> nodes = [.. this.Account.EffectivePermissions];
        _ = canManage ? nodes.Add("organization.settings.manage") : nodes.Remove("organization.settings.manage");
        this.Account = this.Account with { EffectivePermissions = nodes };
        this.ProfileOfOrganization.RaiseChanged();
    }
}
