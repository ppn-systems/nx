// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    private void OnOrganizationProfilePush(string name, Guid logoObjectId)
    {
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        this.Account = this.Account with { OrganizationName = name, OrganizationLogoObjectId = logoObjectId };
        _ = this.StoreOrganizationProfileAsync(name, logoObjectId);
        _organizationProfile.RaiseChanged();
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
