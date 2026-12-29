// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>Deal statements that run inside a transaction another store opened, shared by every writer of deals.</summary>
internal static class DealSessionQueries
{
    /// <summary>Stores the first steps of an organization that has none.</summary>
    public static async Task EnsureStagesAsync(OrganizationDbSession session, OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        using (NpgsqlCommand has = Command(session, DealStageSql.HasStages, organizationId.Value))
        {
            if (await has.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
            {
                return;
            }
        }

        await LockStagesAsync(session, organizationId, ct).ConfigureAwait(false);
        await InsertDefaultStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
    }

    /// <summary>Serializes the writes of the steps of one organization until the transaction ends.</summary>
    public static async Task LockStagesAsync(OrganizationDbSession session, OrganizationId organizationId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(session, DealStageSql.LockStages, organizationId.Value);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Keeps the writes of the steps out until the transaction ends. Take it before any row lock: a write of the steps
    /// holds its lock while it waits for deals. Nothing is taken while the organization has no step, so it has no deal.
    /// </summary>
    public static async Task ShareStagesAsync(OrganizationDbSession session, OrganizationId organizationId, CancellationToken ct)
    {
        using (NpgsqlCommand has = Command(session, DealStageSql.HasStages, organizationId.Value))
        {
            if (await has.ExecuteScalarAsync(ct).ConfigureAwait(false) is not true)
            {
                return;
            }
        }

        using NpgsqlCommand cmd = Command(session, DealStageSql.ShareStages, organizationId.Value);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Inserts the first steps when the organization has none; the caller holds the lock of the steps.</summary>
    public static async Task InsertDefaultStagesAsync(OrganizationDbSession session, OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<DefaultDealStage> defaults = DealRules.DefaultStages;
        using NpgsqlCommand cmd = Command(
            session,
            DealStageSql.InsertDefaults,
            organizationId.Value,
            defaults.Select(static _ => Guid.CreateVersion7()).ToArray(),
            defaults.Select(static s => s.Name).ToArray(),
            defaults.Select(static s => (long)s.ColorArgb).ToArray(),
            now);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens a deal at the first step, with its step row. The caller holds the contact's row lock and the organization has
    /// steps. Returns <see langword="null"/> while the contact has an open deal.
    /// </summary>
    public static async Task<DealRecord?> InsertDealAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        Guid channelAccountId,
        Guid? by,
        DateTimeOffset now,
        CancellationToken ct)
    {
        Guid stageId = await LockFirstStageAsync(session, organizationId, ct).ConfigureAwait(false);
        DealRecord? deal;
        using (NpgsqlCommand insert = Command(session, DealSql.Insert, organizationId.Value, Guid.CreateVersion7(), contactId, stageId, channelAccountId == Guid.Empty ? null : channelAccountId, by, now))
        {
            deal = await ReadOneAsync(insert, ct).ConfigureAwait(false);
        }

        if (deal is not null)
        {
            await InsertStepAsync(session, organizationId, deal.Id, stageId, by, now, ct).ConfigureAwait(false);
        }

        return deal;
    }

    /// <summary>The first active step, share-locked so that it cannot be archived before the transaction ends.</summary>
    public static async Task<Guid> LockFirstStageAsync(OrganizationDbSession session, OrganizationId organizationId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(session, DealSql.LockFirstStage, organizationId.Value);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is Guid id
            ? id
            : throw new InvalidOperationException("The organization has no active deal step.");
    }

    /// <summary>Records that a deal reached a step.</summary>
    public static async Task InsertStepAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid dealId,
        Guid stageId,
        Guid? by,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(session, DealSql.InsertStep, organizationId.Value, Guid.CreateVersion7(), dealId, stageId, by, now);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Moves every deal of the merged contacts onto the survivor, keeping one open deal: the survivor's, else the newest.
    /// The others that were open are closed as merged, and their need fills an empty one. The caller holds the row locks of
    /// all the contacts. Returns every deal that changed, as it stands.
    /// </summary>
    public static async Task<IReadOnlyList<DealRecord>> MergeAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid[] sourceContactIds,
        Guid survivorId,
        Guid by,
        DateTimeOffset now,
        CancellationToken ct)
    {
        List<DealRecord> open;
        using (NpgsqlCommand cmd = Command(session, DealSql.LockDealsForMerge, organizationId.Value, (Guid[])[survivorId, .. sourceContactIds], survivorId))
        {
            open = await ReadAsync(cmd, ct).ConfigureAwait(false);
        }

        Dictionary<Guid, DealRecord> changed = [];
        if (open.Count > 1)
        {
            Guid[] losers = [.. open.Skip(1).Select(static d => d.Id)];
            using NpgsqlCommand close = Command(session, DealSql.CloseMerged, organizationId.Value, losers, by, now);
            Collect(changed, await ReadAsync(close, ct).ConfigureAwait(false));
        }

        using (NpgsqlCommand move = Command(session, DealSql.MoveDealsToSurvivor, organizationId.Value, sourceContactIds, survivorId, now))
        {
            Collect(changed, await ReadAsync(move, ct).ConfigureAwait(false));
        }

        if (open.Count > 1 && open[0].Need.Length == 0 && open.Skip(1).FirstOrDefault(static d => d.Need.Length > 0) is { } giver)
        {
            using NpgsqlCommand need = Command(session, DealSql.SetNeedForMerge, organizationId.Value, open[0].Id, giver.Need, now);
            Collect(changed, await ReadAsync(need, ct).ConfigureAwait(false));
        }

        using (NpgsqlCommand account = Command(session, DealSql.SetAccountForMerge, organizationId.Value, survivorId, now))
        {
            Collect(changed, await ReadAsync(account, ct).ConfigureAwait(false));
        }

        return [.. changed.Values];
    }

    /// <summary>A command of the session with its positional parameters.</summary>
    public static NpgsqlCommand Command(OrganizationDbSession session, string sql, params object?[] parameters)
    {
        NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        foreach (object? value in parameters)
        {
            _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
        }

        return cmd;
    }

    /// <summary>Reads the deals a statement returns, in the column order of <see cref="DealSqlColumns.Deal"/>.</summary>
    public static async Task<List<DealRecord>> ReadAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<DealRecord> deals = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                deals.Add(await ReadRowAsync(reader, 0, ct).ConfigureAwait(false));
            }
        }

        return deals;
    }

    /// <summary>The deal whose <c>DealSqlColumns</c> start at ordinal <paramref name="at"/> of the current row.</summary>
    public static async Task<DealRecord> ReadRowAsync(NpgsqlDataReader reader, int at, CancellationToken ct)
    {
        return new DealRecord
        {
            Id = reader.GetGuid(at + 0),
            ContactId = reader.GetGuid(at + 1),
            StageId = reader.GetGuid(at + 2),
            Need = reader.GetString(at + 3),
            Amount = await reader.IsDBNullAsync(at + 4, ct).ConfigureAwait(false) ? null : reader.GetInt64(at + 4),
            Outcome = (DealOutcome)(byte)reader.GetInt16(at + 5),
            LostReason = (DealLostReason)(byte)reader.GetInt16(at + 6),
            OpenedBy = await reader.ReadNullableGuidAsync(at + 7, ct).ConfigureAwait(false),
            ChannelAccountId = await reader.ReadNullableGuidAsync(at + 8, ct).ConfigureAwait(false) ?? Guid.Empty,
            OpenedAt = await reader.GetFieldValueAsync<DateTimeOffset>(at + 9, ct).ConfigureAwait(false),
            ChangedAt = await reader.GetFieldValueAsync<DateTimeOffset>(at + 10, ct).ConfigureAwait(false),
            ClosedAt = await reader.ReadNullableDateTimeOffsetAsync(at + 11, ct).ConfigureAwait(false),
            ClosedBy = await reader.ReadNullableGuidAsync(at + 12, ct).ConfigureAwait(false),
            Version = reader.GetInt64(at + 13),
        };
    }

    /// <summary>The first deal a statement returns, or <see langword="null"/>.</summary>
    public static async Task<DealRecord?> ReadOneAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<DealRecord> deals = await ReadAsync(cmd, ct).ConfigureAwait(false);
        return deals.Count == 0 ? null : deals[0];
    }

    private static void Collect(Dictionary<Guid, DealRecord> target, List<DealRecord> deals)
    {
        foreach (DealRecord deal in deals)
        {
            target[deal.Id] = deal;
        }
    }
}
