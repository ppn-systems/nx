// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Infrastructure.Persistence.Omnichannel.Deals;

/// <summary>A pipeline as stored. <c>Usable</c> says whether the member it was read for may put a customer into it.</summary>
internal sealed record PipelineRow(
    Guid Id,
    string Name,
    int SortOrder,
    bool Archived,
    Guid OwnerMemberId,
    bool ForEverybody,
    bool IsFirst,
    bool IsDefault,
    bool Usable)
{
    /// <summary>What the steps of the pipeline store: nothing for the first one.</summary>
    public Guid? StageKey => this.IsFirst ? null : this.Id;
}

/// <summary>Where a step stands, and whether the member it was read for may put a customer into its pipeline.</summary>
internal sealed record StagePlace(Guid PipelineId, bool StageArchived, bool PipelineArchived, bool Usable);

/// <summary>Deal statements that run inside a transaction another store opened, shared by every writer of deals.</summary>
internal static class DealSessionQueries
{
    /// <summary>
    /// Stores the first pipeline and the first steps of an organization that has none. Call it before any row lock of the
    /// caller where that is possible.
    /// </summary>
    public static async Task EnsureStagesAsync(OrganizationDbSession session, OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        await EnsureFirstPipelineAsync(session, organizationId, now, ct).ConfigureAwait(false);
        using (NpgsqlCommand has = session.CreateCommand(DealStageSql.HasStages, organizationId.Value))
        {
            if (await has.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
            {
                return;
            }
        }

        await LockStagesAsync(session, organizationId, ct).ConfigureAwait(false);
        await InsertDefaultStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Stores the first pipeline when the organization has none. It takes no lock of the steps, because an inbound message
    /// gets here while it holds rows.
    /// </summary>
    public static async Task EnsureFirstPipelineAsync(OrganizationDbSession session, OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        using (NpgsqlCommand has = session.CreateCommand(DealPipelineSql.HasFirst, organizationId.Value))
        {
            if (await has.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
            {
                return;
            }
        }

        using NpgsqlCommand insert = session.CreateCommand(DealPipelineSql.InsertFirst, organizationId.Value, Guid.CreateVersion7(), DealRules.FirstPipelineName, now);
        _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Serializes the writes of the steps of one organization until the transaction ends.</summary>
    public static async Task LockStagesAsync(OrganizationDbSession session, OrganizationId organizationId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = session.CreateCommand(DealStageSql.LockStages, organizationId.Value);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Keeps the writes of the steps out until the transaction ends. Take it before any row lock: a write of the steps
    /// holds its lock while it waits for deals. Nothing is taken while the organization has no step, so it has no deal.
    /// </summary>
    public static async Task ShareStagesAsync(OrganizationDbSession session, OrganizationId organizationId, CancellationToken ct)
    {
        using (NpgsqlCommand has = session.CreateCommand(DealStageSql.HasStages, organizationId.Value))
        {
            if (await has.ExecuteScalarAsync(ct).ConfigureAwait(false) is not true)
            {
                return;
            }
        }

        using NpgsqlCommand cmd = session.CreateCommand(DealStageSql.ShareStages, organizationId.Value);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Inserts the first steps when the organization has none; the caller holds the lock of the steps.</summary>
    public static async Task InsertDefaultStagesAsync(OrganizationDbSession session, OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<DefaultDealStage> defaults = DealRules.DefaultStages;
        using NpgsqlCommand cmd = session.CreateCommand(
            DealStageSql.InsertDefaults,
            organizationId.Value,
            defaults.Select(static _ => Guid.CreateVersion7()).ToArray(),
            defaults.Select(static s => s.Name).ToArray(),
            defaults.Select(static s => (long)s.ColorArgb).ToArray(),
            now);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens a deal at a step, with its step row. The caller holds the contact's row lock and the step's share lock. Returns
    /// <see langword="null"/> while the contact has an open deal.
    /// </summary>
    public static async Task<DealRecord?> InsertDealAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        Guid stageId,
        Guid channelAccountId,
        Guid? by,
        DateTimeOffset now,
        CancellationToken ct)
    {
        DealRecord? deal;
        using (NpgsqlCommand insert = session.CreateCommand(DealSql.Insert, organizationId.Value, Guid.CreateVersion7(), contactId, stageId, channelAccountId == Guid.Empty ? null : channelAccountId, by, now))
        {
            deal = await ReadOneAsync(insert, ct).ConfigureAwait(false);
        }

        if (deal is not null)
        {
            await InsertStepAsync(session, organizationId, deal.Id, stageId, by, now, ct).ConfigureAwait(false);
        }

        return deal;
    }

    /// <summary>
    /// The first active step of a pipeline, or of the default one for <see cref="Guid.Empty"/>, share-locked so that neither
    /// can be archived before the transaction ends. <see cref="Guid.Empty"/> when there is none.
    /// </summary>
    public static async Task<Guid> LockFirstStageAsync(OrganizationDbSession session, OrganizationId organizationId, Guid pipelineId, CancellationToken ct)
    {
        // A statement that waited for an archive or for another default sees the row it waited for gone, and only the next
        // one sees what took its place.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            using NpgsqlCommand cmd = new(DealSql.LockFirstStage, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = pipelineId == Guid.Empty ? DBNull.Value : pipelineId });
            if (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is Guid id)
            {
                return id;
            }
        }

        return Guid.Empty;
    }

    /// <summary>One pipeline, with whether the member may put a customer into it, or <see langword="null"/>.</summary>
    public static async Task<PipelineRow?> ReadPipelineAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid pipelineId,
        DealActor actor,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = session.CreateCommand(DealPipelineSql.Get, organizationId.Value, pipelineId, actor.MemberId, actor.ManagesAll);
        List<PipelineRow> rows = await ReadPipelinesAsync(cmd, ct).ConfigureAwait(false);
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>The pipelines a statement returns.</summary>
    public static async Task<List<PipelineRow>> ReadPipelinesAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<PipelineRow> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new PipelineRow(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetInt32(2),
                    reader.GetBoolean(3),
                    await reader.ReadNullableGuidAsync(4, ct).ConfigureAwait(false) ?? Guid.Empty,
                    reader.GetBoolean(5),
                    reader.GetBoolean(6),
                    reader.GetBoolean(7),
                    reader.GetBoolean(8)));
            }
        }

        return rows;
    }

    /// <summary>
    /// The step with its pipeline, share-locked, and whether the member may put a customer into that pipeline, or
    /// <see langword="null"/> when there is no such step.
    /// </summary>
    public static async Task<StagePlace?> LockStageAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid stageId,
        DealActor actor,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = session.CreateCommand(DealPipelineSql.LockStageForDeal, organizationId.Value, stageId, actor.MemberId, actor.ManagesAll);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? new StagePlace(reader.GetGuid(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3))
                : null;
        }
    }

    /// <summary>The steps a statement returns, each with its pipeline.</summary>
    public static async Task<List<DealStageRecord>> ReadStagesAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<DealStageRecord> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new DealStageRecord
                {
                    Id = reader.GetGuid(0),
                    Name = reader.GetString(1),
                    ColorArgb = (uint)reader.GetInt64(2),
                    SortOrder = reader.GetInt32(3),
                    Archived = reader.GetBoolean(4),
                    PipelineId = reader.GetGuid(5),
                });
            }
        }

        return rows;
    }

    /// <summary>
    /// Opens the session of a write of the pipelines or the steps: the lock of the steps, then the first pipeline and steps if
    /// there are none.
    /// </summary>
    public static async Task<OrganizationDbSession> OpenForWriteAsync(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(dataSource, organizationId, ct).ConfigureAwait(false);
        try
        {
            await LockStagesAsync(session, organizationId, ct).ConfigureAwait(false);
            await EnsureStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Moves open deals to <paramref name="stageId"/> and records that each of them reached it. <paramref name="moveSql"/> names
    /// the deals: $1 organization, $2 <paramref name="fromId"/>, $3 the step, $4 now; it returns their ids.
    /// </summary>
    public static async Task MoveOpenDealsAsync(
        OrganizationDbSession session,
        string moveSql,
        OrganizationId organizationId,
        Guid fromId,
        Guid stageId,
        Guid? by,
        DateTimeOffset now,
        CancellationToken ct)
    {
        List<Guid> deals = [];
        using (NpgsqlCommand move = session.CreateCommand(moveSql, organizationId.Value, fromId, stageId, now))
        {
            NpgsqlDataReader reader = await move.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    deals.Add(reader.GetGuid(0));
                }
            }
        }

        using NpgsqlCommand steps = session.CreateCommand(
            DealSql.InsertSteps,
            organizationId.Value,
            deals.Select(static _ => Guid.CreateVersion7()).ToArray(),
            deals.ToArray(),
            stageId,
            by,
            now);
        _ = await steps.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
        using NpgsqlCommand cmd = session.CreateCommand(DealSql.InsertStep, organizationId.Value, Guid.CreateVersion7(), dealId, stageId, by, now);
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
        using (NpgsqlCommand cmd = session.CreateCommand(DealSql.LockDealsForMerge, organizationId.Value, (Guid[])[survivorId, .. sourceContactIds], survivorId))
        {
            open = await ReadAsync(cmd, ct).ConfigureAwait(false);
        }

        Dictionary<Guid, DealRecord> changed = [];
        if (open.Count > 1)
        {
            Guid[] losers = [.. open.Skip(1).Select(static d => d.Id)];
            using NpgsqlCommand close = session.CreateCommand(DealSql.CloseMerged, organizationId.Value, losers, by, now);
            Collect(changed, await ReadAsync(close, ct).ConfigureAwait(false));
        }

        using (NpgsqlCommand move = session.CreateCommand(DealSql.MoveDealsToSurvivor, organizationId.Value, sourceContactIds, survivorId, now))
        {
            Collect(changed, await ReadAsync(move, ct).ConfigureAwait(false));
        }

        if (open.Count > 1 && open[0].Need.Length == 0 && open.Skip(1).FirstOrDefault(static d => d.Need.Length > 0) is { } giver)
        {
            using NpgsqlCommand need = session.CreateCommand(DealSql.SetNeedForMerge, organizationId.Value, open[0].Id, giver.Need, now);
            Collect(changed, await ReadAsync(need, ct).ConfigureAwait(false));
        }

        using (NpgsqlCommand account = session.CreateCommand(DealSql.SetAccountForMerge, organizationId.Value, survivorId, now))
        {
            Collect(changed, await ReadAsync(account, ct).ConfigureAwait(false));
        }

        return [.. changed.Values];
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
