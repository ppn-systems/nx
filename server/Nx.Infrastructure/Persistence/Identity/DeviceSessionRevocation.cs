// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Identity;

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
        using (NpgsqlCommand cmd = new(IdentitySql.RevokeAllMemberSessions, db.Connection, db.Transaction))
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

        for (int i = 0; i < revokedIds.Count; i++)
        {
            using NpgsqlCommand delLookup = new(IdentitySql.DeleteTokenLookupBySession, db.Connection, db.Transaction);
            _ = delLookup.Parameters.AddWithValue(organizationId.Value);
            _ = delLookup.Parameters.AddWithValue(revokedIds[i].Value);
            _ = await delLookup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return revokedIds;
    }
}
