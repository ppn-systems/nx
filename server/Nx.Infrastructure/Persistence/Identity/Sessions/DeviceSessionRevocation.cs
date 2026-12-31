// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Identity.Sessions;

/// <summary>Revokes all active device sessions of a member inside an already-open <see cref="OrganizationDbSession"/> transaction; shared by session and administration stores.</summary>
internal static class DeviceSessionRevocation
{
    internal static async Task<List<DeviceSessionId>> RevokeAllSessionsCoreAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        List<DeviceSessionId> revokedIds = [];
        using (NpgsqlCommand cmd = new(DeviceSessionSql.RevokeAllMemberSessions, db.Connection, db.Transaction))
        {
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue((short)reason);
            _ = cmd.Parameters.AddWithValue(nowUtc);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    revokedIds.Add(new DeviceSessionId(reader.GetGuid(0)));
                }
            }
        }

        await DeleteTokenLookupsAsync(db, organizationId, ToGuids(revokedIds), ct).ConfigureAwait(false);

        return revokedIds;
    }

    /// <summary>Deletes the token-lookup rows of every session in <paramref name="sessionIds"/> in one statement.</summary>
    internal static async Task DeleteTokenLookupsAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        IReadOnlyList<Guid> sessionIds,
        CancellationToken ct)
    {
        if (sessionIds.Count == 0)
        {
            return;
        }

        Guid[] ids = new Guid[sessionIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = sessionIds[i];
        }

        using NpgsqlCommand delLookups = new(DeviceSessionSql.DeleteTokenLookupBySessions, db.Connection, db.Transaction);
        _ = delLookups.Parameters.AddWithValue(organizationId.Value);
        _ = delLookups.Parameters.AddWithValue(ids);
        _ = await delLookups.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    internal static List<Guid> ToGuids(IReadOnlyList<DeviceSessionId> sessionIds)
    {
        List<Guid> ids = new(sessionIds.Count);
        for (int i = 0; i < sessionIds.Count; i++)
        {
            ids.Add(sessionIds[i].Value);
        }

        return ids;
    }
}
