// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Infrastructure.Persistence.Identity.Roles;

/// <summary>Serializes last-owner decisions inside an organization transaction.</summary>
internal static class OwnerGuard
{
    /// <summary>
    /// Locks every active owner row (<c>FOR UPDATE</c>, id order) and returns <see langword="true"/> when taking the owner
    /// role away from <paramref name="memberId"/> (disable, role change, erasure) would leave no active owner without an
    /// expiry. The answer reflects every concurrent owner change that has committed.
    /// </summary>
    /// <remarks>
    /// Under READ COMMITTED a blocked <c>FOR UPDATE</c> re-checks only the quals of the locked table (<c>member</c>)
    /// against the updated row; the <c>EXISTS</c> over <c>member_role</c>/<c>organization_role</c> keeps the statement's
    /// original snapshot. After a concurrent demotion commits, a waiting transaction could therefore still read the
    /// demoted member as an owner. The statement is executed twice: the first execution acquires the locks (and waits),
    /// the second is a new statement with a fresh snapshot that returns the committed truth while the locks are held.
    /// Only the second result is returned.
    /// </remarks>
    public static async Task<bool> LockOwnersAndCheckLastPermanentAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);

        bool isOwner = false;
        bool otherPermanentOwner = false;
        for (int pass = 0; pass < 2; pass++)
        {
            isOwner = false;
            otherPermanentOwner = false;
            using NpgsqlCommand lockOwners = new(OrganizationRoleSql.LockActiveOwners, db.Connection, db.Transaction);
            _ = lockOwners.Parameters.AddWithValue(organizationId.Value);
            _ = lockOwners.Parameters.AddWithValue(SystemRoleCatalog.OwnerSlug);
            _ = lockOwners.Parameters.AddWithValue(nowUtc);
            NpgsqlDataReader reader = await lockOwners.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    if (reader.GetGuid(0) == memberId.Value)
                    {
                        isOwner = true;
                    }
                    else if (reader.GetBoolean(1))
                    {
                        otherPermanentOwner = true;
                    }
                }
            }
        }

        return isOwner && !otherPermanentOwner;
    }
}
