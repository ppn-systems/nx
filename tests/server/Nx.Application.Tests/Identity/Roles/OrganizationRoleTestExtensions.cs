// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Application.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>Role calls for tests that are not about revisions: they name the revision the role has now.</summary>
internal static class OrganizationRoleTestExtensions
{
    public static async Task<OpStatus> DeleteCurrentRoleAsync(this OrganizationRbacService rbac, RequestContext context, string slug)
        => await rbac.DeleteOrganizationRoleAsync(context, slug, await rbac.RevisionOfAsync(context, slug).ConfigureAwait(false)).ConfigureAwait(false);

    public static async Task<long> RevisionOfAsync(this OrganizationRbacService rbac, RequestContext context, string slug)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await rbac.ListRolesAsync(context).ConfigureAwait(false);
        foreach (OrganizationRoleDefinition role in roles)
        {
            if (string.Equals(role.Slug, slug, StringComparison.Ordinal))
            {
                return role.Revision;
            }
        }

        return 0;
    }
}
