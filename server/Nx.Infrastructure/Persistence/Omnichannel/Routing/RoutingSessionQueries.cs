// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Infrastructure.Persistence.Omnichannel.Routing;

/// <summary>Session-level reads and writes shared by the routing stores; every statement comes from <see cref="RoutingSql"/>.</summary>
internal static class RoutingSessionQueries
{
    internal static async Task<IReadOnlyList<RoutingAgent>> ReadAgentsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoutingSql.GetAgents, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, channelAccountId);

        List<RoutingAgent> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                DateTimeOffset? last = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                    ? null
                    : await reader.GetFieldValueAsync<DateTimeOffset>(3, ct).ConfigureAwait(false);
                rows.Add(new RoutingAgent(reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2), last));
            }
        }

        return rows;
    }

    internal static async Task<IReadOnlyList<CycleSlot>> ReadCycleAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoutingSql.GetCycle, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, channelAccountId);

        List<CycleSlot> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new CycleSlot(reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2)));
            }
        }

        return rows;
    }

    internal static async Task<IReadOnlyList<AgentLoad>> ReadLoadsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct)
    {
        if (memberIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = new Guid[memberIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = memberIds[i];
        }

        using NpgsqlCommand cmd = new(RoutingSql.GetLoads, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, ids);

        List<AgentLoad> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new AgentLoad(reader.GetGuid(0), reader.GetInt32(1)));
            }
        }

        return rows;
    }

    internal static async Task LockAccountAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoutingSql.AdvisoryLock, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, channelAccountId);
        _ = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
    }

    internal static async Task ExecuteAsync(OrganizationDbSession session, string sql, CancellationToken ct, params object[] values)
    {
        using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        for (int i = 0; i < values.Length; i++)
        {
            Add(cmd, values[i]);
        }

        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    internal static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    internal static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
