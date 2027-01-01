// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Identity.Roles;

/// <summary>
/// A write that rests on a decision about the role catalog. No lock is held while deciding: the write names the catalog
/// it was decided on, and when another one is committed by then, everything is read and decided again.
/// </summary>
internal static class RoleCatalogDecision
{
    private const int MaxAttempts = 3;

    /// <summary>
    /// Reads the catalog and runs <paramref name="decideAndWrite"/> on it, again while that reports a changed catalog;
    /// returns <paramref name="stale"/> when it still does the third time.
    /// </summary>
    public static async Task<TResult> WriteAsync<TResult>(
        IOrganizationRoleStore roleStore,
        OrganizationId organizationId,
        Func<IReadOnlyList<OrganizationRoleDefinition>, RoleCatalogStamp, Task<(bool CatalogChanged, TResult Result)>> decideAndWrite,
        TResult stale,
        CancellationToken ct)
    {
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            IReadOnlyList<OrganizationRoleDefinition> catalog = await roleStore
                .ListOrganizationRolesAsync(organizationId, ct)
                .ConfigureAwait(false);

            (bool catalogChanged, TResult result) = await decideAndWrite(catalog, RoleCatalogStamp.Of(catalog)).ConfigureAwait(false);
            if (!catalogChanged)
            {
                return result;
            }
        }

        return stale;
    }
}
