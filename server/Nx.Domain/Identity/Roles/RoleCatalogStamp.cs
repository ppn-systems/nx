// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Identifies the state of an organization's role catalog. Every write of a role gives it a revision higher than any
/// before it and a delete lowers the number of roles, so two equal stamps are the same catalog.
/// </summary>
/// <param name="Count">Number of roles.</param>
/// <param name="HighestRevision">The highest revision among them; <c>0</c> without roles.</param>
public readonly record struct RoleCatalogStamp(int Count, long HighestRevision)
{
    /// <summary>The stamp of <paramref name="catalog"/>, which must be the whole catalog of one organization.</summary>
    public static RoleCatalogStamp Of(IReadOnlyList<OrganizationRoleDefinition> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        long highest = 0;
        for (int i = 0; i < catalog.Count; i++)
        {
            highest = Math.Max(highest, catalog[i].Revision);
        }

        return new RoleCatalogStamp(catalog.Count, highest);
    }
}
