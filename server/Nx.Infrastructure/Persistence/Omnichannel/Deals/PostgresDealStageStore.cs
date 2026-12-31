// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Omnichannel.Deals;

/// <summary>PostgreSQL implementation of <see cref="IDealStageStore"/> under forced row-level security.</summary>
public sealed class PostgresDealStageStore : IDealStageStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDealStageStore"/>.</summary>
    public PostgresDealStageStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DealStageRecord>> ListAsync(
        OrganizationId organizationId,
        bool includeArchived,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            await DealSessionQueries.EnsureStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
            IReadOnlyList<DealStageRecord> stages;
            using (NpgsqlCommand cmd = DealSessionQueries.Command(session, DealStageSql.ListDefault, organizationId.Value, includeArchived))
            {
                stages = await DealSessionQueries.ReadStagesAsync(cmd, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return stages;
        }
    }

    /// <inheritdoc />
    public async Task<DealStageSet> ListEveryAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            await DealSessionQueries.EnsureStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
            Guid defaultId;
            using (NpgsqlCommand cmd = DealSessionQueries.Command(session, DealPipelineSql.GetDefaultId, organizationId.Value))
            {
                defaultId = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is Guid id ? id : Guid.Empty;
            }

            IReadOnlyList<DealStageRecord> stages;
            using (NpgsqlCommand cmd = DealSessionQueries.Command(session, DealStageSql.ListEvery, organizationId.Value))
            {
                stages = await DealSessionQueries.ReadStagesAsync(cmd, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new DealStageSet(defaultId, stages);
        }
    }

    /// <inheritdoc />
    public async Task<DealStageUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        DealActor actor,
        Guid stageId,
        Guid pipelineId,
        string name,
        uint colorArgb,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession session = await this.OpenForWriteAsync(organizationId, now, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                Guid id = stageId;
                if (stageId == Guid.Empty)
                {
                    Guid wanted = pipelineId;
                    if (wanted == Guid.Empty)
                    {
                        using NpgsqlCommand find = DealSessionQueries.Command(session, DealPipelineSql.GetDefaultId, organizationId.Value);
                        wanted = await find.ExecuteScalarAsync(ct).ConfigureAwait(false) is Guid found ? found : Guid.Empty;
                    }

                    if (await DealSessionQueries.ReadPipelineAsync(session, organizationId, wanted, actor, ct).ConfigureAwait(false) is not { Archived: false } pipeline)
                    {
                        return new DealStageUpsertResult(DealStageWriteStatus.NotFound, Guid.Empty);
                    }

                    if (!actor.MayChange(pipeline.OwnerMemberId))
                    {
                        return new DealStageUpsertResult(DealStageWriteStatus.Forbidden, Guid.Empty);
                    }

                    if (await CountActiveAsync(session, organizationId, pipeline.StageKey, ct).ConfigureAwait(false) >= DealRules.MaxActiveStages)
                    {
                        return new DealStageUpsertResult(DealStageWriteStatus.LimitReached, Guid.Empty);
                    }

                    id = Guid.CreateVersion7();
                    using NpgsqlCommand insert = DealSessionQueries.Command(session, DealStageSql.Insert, organizationId.Value, id, name, (long)colorArgb, now);
                    AddKey(insert, pipeline.StageKey);
                    _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    if (await GetLockedAsync(session, organizationId, stageId, ct).ConfigureAwait(false) is not { } current)
                    {
                        return new DealStageUpsertResult(DealStageWriteStatus.NotFound, Guid.Empty);
                    }

                    if (!actor.MayChange(current.Owner))
                    {
                        return new DealStageUpsertResult(DealStageWriteStatus.Forbidden, Guid.Empty);
                    }

                    if (current.PipelineArchived)
                    {
                        return new DealStageUpsertResult(DealStageWriteStatus.Invalid, Guid.Empty);
                    }

                    if (current.Stage.Name == name && current.Stage.ColorArgb == colorArgb)
                    {
                        await session.CommitAsync(ct).ConfigureAwait(false);
                        return new DealStageUpsertResult(DealStageWriteStatus.Ok, stageId);
                    }

                    using NpgsqlCommand update = DealSessionQueries.Command(session, DealStageSql.Update, organizationId.Value, stageId, name, (long)colorArgb, now);
                    _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit with { TargetId = id }, ct).ConfigureAwait(false);
                await session.CommitAsync(ct).ConfigureAwait(false);
                return new DealStageUpsertResult(DealStageWriteStatus.Ok, id);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return new DealStageUpsertResult(DealStageWriteStatus.NameConflict, Guid.Empty);
            }
        }
    }

    /// <inheritdoc />
    public async Task<DealStageWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        DealActor actor,
        Guid stageId,
        bool archived,
        Guid moveToStageId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession session = await this.OpenForWriteAsync(organizationId, now, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                if (await GetLockedAsync(session, organizationId, stageId, ct).ConfigureAwait(false) is not { } current)
                {
                    return DealStageWriteStatus.NotFound;
                }

                if (!actor.MayChange(current.Owner))
                {
                    return DealStageWriteStatus.Forbidden;
                }

                if (current.PipelineArchived)
                {
                    return DealStageWriteStatus.Invalid;
                }

                if (current.Stage.Archived == archived)
                {
                    await session.CommitAsync(ct).ConfigureAwait(false);
                    return DealStageWriteStatus.Ok;
                }

                long active = await CountActiveAsync(session, organizationId, current.Key, ct).ConfigureAwait(false);
                if (!archived && active >= DealRules.MaxActiveStages)
                {
                    return DealStageWriteStatus.LimitReached;
                }

                if (archived)
                {
                    if (active <= 1)
                    {
                        return DealStageWriteStatus.LastStage;
                    }

                    DealStageWriteStatus moved = await MoveOpenDealsAsync(session, organizationId, actor, current, moveToStageId, now, audit, ct).ConfigureAwait(false);
                    if (moved != DealStageWriteStatus.Ok)
                    {
                        return moved;
                    }
                }

                using (NpgsqlCommand set = DealSessionQueries.Command(session, DealStageSql.SetArchived, organizationId.Value, stageId, archived, now))
                {
                    _ = await set.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit with { TargetId = stageId }, ct).ConfigureAwait(false);
                await session.CommitAsync(ct).ConfigureAwait(false);
                return DealStageWriteStatus.Ok;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return DealStageWriteStatus.NameConflict;
            }
        }
    }

    /// <inheritdoc />
    public async Task<DealStageWriteStatus> ReorderAsync(
        OrganizationId organizationId,
        DealActor actor,
        IReadOnlyList<Guid> stageIds,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stageIds);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession session = await this.OpenForWriteAsync(organizationId, now, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // The first step named says which pipeline is put in order.
            if (stageIds.Count == 0
                || await GetLockedAsync(session, organizationId, stageIds[0], ct).ConfigureAwait(false) is not { PipelineArchived: false } first)
            {
                return DealStageWriteStatus.Invalid;
            }

            if (!actor.MayChange(first.Owner))
            {
                return DealStageWriteStatus.Forbidden;
            }

            List<Guid> current = [];
            using (NpgsqlCommand list = DealSessionQueries.Command(session, DealStageSql.ListActiveIds, organizationId.Value))
            {
                AddKey(list, first.Key);
                NpgsqlDataReader reader = await list.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        current.Add(reader.GetGuid(0));
                    }
                }
            }

            if (stageIds.Count != current.Count || !stageIds.ToHashSet().SetEquals(current))
            {
                return DealStageWriteStatus.Invalid;
            }

            if (!stageIds.SequenceEqual(current))
            {
                using NpgsqlCommand order = DealSessionQueries.Command(session, DealStageSql.Reorder, organizationId.Value, stageIds.ToArray(), now);
                _ = await order.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return DealStageWriteStatus.Ok;
        }
    }

    // The open deals of an archived step move to another one, each with its step row. The archived step is locked, so no
    // deal reaches it meanwhile.
    private static async Task<DealStageWriteStatus> MoveOpenDealsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        DealActor actor,
        LockedStage from,
        Guid moveToStageId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct)
    {
        Guid stageId = from.Stage.Id;
        using (NpgsqlCommand count = DealSessionQueries.Command(session, DealSql.CountOpenDealsOfStage, organizationId.Value, stageId))
        {
            if (await count.ExecuteScalarAsync(ct).ConfigureAwait(false) is 0L)
            {
                return DealStageWriteStatus.Ok;
            }
        }

        // As for a single move: nobody moves a customer they do not see, and no deal stays behind on an archived step.
        if (!actor.ManagesAll)
        {
            using NpgsqlCommand unseen = DealSessionQueries.Command(session, DealSql.HasUnseenOpenDealsOfStage, organizationId.Value, actor.MemberId, stageId);
            if (await unseen.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
            {
                return DealStageWriteStatus.Forbidden;
            }
        }

        if (moveToStageId == Guid.Empty)
        {
            return DealStageWriteStatus.MoveTargetRequired;
        }

        if (moveToStageId == stageId
            || await GetLockedAsync(session, organizationId, moveToStageId, ct).ConfigureAwait(false) is not { Stage.Archived: false } to
            || to.Stage.PipelineId != from.Stage.PipelineId)
        {
            return DealStageWriteStatus.Invalid;
        }

        List<Guid> deals = [];
        using (NpgsqlCommand move = DealSessionQueries.Command(session, DealSql.MoveOpenDealsOfStage, organizationId.Value, stageId, moveToStageId, now))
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

        using NpgsqlCommand steps = DealSessionQueries.Command(
            session,
            DealSql.InsertSteps,
            organizationId.Value,
            deals.Select(static _ => Guid.CreateVersion7()).ToArray(),
            deals.ToArray(),
            moveToStageId,
            audit.ActorMemberId?.Value,
            now);
        _ = await steps.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return DealStageWriteStatus.Ok;
    }

    private static async Task<long> CountActiveAsync(OrganizationDbSession session, OrganizationId organizationId, Guid? key, CancellationToken ct)
    {
        using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealStageSql.CountActive, organizationId.Value);
        AddKey(cmd, key);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
    }

    private static void AddKey(NpgsqlCommand cmd, Guid? key)
        => _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = key is { } id ? id : DBNull.Value });

    // FOR NO KEY UPDATE: it makes a deal that is being put on the step wait, and not one whose foreign keys are only re-checked.
    private static async Task<LockedStage?> GetLockedAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid stageId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealStageSql.GetLocked, organizationId.Value, stageId);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            DealStageRecord stage = new()
            {
                Id = reader.GetGuid(0),
                Name = reader.GetString(1),
                ColorArgb = (uint)reader.GetInt64(2),
                SortOrder = reader.GetInt32(3),
                Archived = reader.GetBoolean(4),
                PipelineId = reader.GetGuid(5),
            };
            return new LockedStage(
                stage,
                await reader.ReadNullableGuidAsync(6, ct).ConfigureAwait(false) ?? Guid.Empty,
                reader.GetBoolean(7),
                await reader.ReadNullableGuidAsync(8, ct).ConfigureAwait(false));
        }
    }

    // Every write starts the same way: the lock of the steps, then the first pipeline and steps if there are none.
    private async Task<OrganizationDbSession> OpenForWriteAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        try
        {
            await DealSessionQueries.LockStagesAsync(session, organizationId, ct).ConfigureAwait(false);
            await DealSessionQueries.EnsureStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Owner is Guid.Empty for a shared pipeline; Key is what the steps of the pipeline store.
    private sealed record LockedStage(DealStageRecord Stage, Guid Owner, bool PipelineArchived, Guid? Key);
}
