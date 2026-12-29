// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence.Omnichannel;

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
            using (NpgsqlCommand cmd = DealSessionQueries.Command(session, includeArchived ? DealStageSql.ListAll : DealStageSql.ListActive, organizationId.Value))
            {
                stages = await ReadAsync(cmd, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return stages;
        }
    }

    /// <inheritdoc />
    public async Task<DealStageUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        Guid stageId,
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
                    if (await CountActiveAsync(session, organizationId, ct).ConfigureAwait(false) >= DealRules.MaxActiveStages)
                    {
                        return new DealStageUpsertResult(DealStageWriteStatus.LimitReached, Guid.Empty);
                    }

                    id = Guid.CreateVersion7();
                    using NpgsqlCommand insert = DealSessionQueries.Command(session, DealStageSql.Insert, organizationId.Value, id, name, (long)colorArgb, now);
                    _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    if (await GetLockedAsync(session, organizationId, stageId, ct).ConfigureAwait(false) is not { } current)
                    {
                        return new DealStageUpsertResult(DealStageWriteStatus.NotFound, Guid.Empty);
                    }

                    if (current.Name == name && current.ColorArgb == colorArgb)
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

                if (current.Archived == archived)
                {
                    await session.CommitAsync(ct).ConfigureAwait(false);
                    return DealStageWriteStatus.Ok;
                }

                long active = await CountActiveAsync(session, organizationId, ct).ConfigureAwait(false);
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

                    DealStageWriteStatus moved = await MoveOpenDealsAsync(session, organizationId, stageId, moveToStageId, now, audit, ct).ConfigureAwait(false);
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
            IReadOnlyList<DealStageRecord> active;
            using (NpgsqlCommand list = DealSessionQueries.Command(session, DealStageSql.ListActive, organizationId.Value))
            {
                active = await ReadAsync(list, ct).ConfigureAwait(false);
            }

            Guid[] current = [.. active.Select(static s => s.Id)];
            if (stageIds.Count != current.Length || !stageIds.ToHashSet().SetEquals(current))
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
        Guid stageId,
        Guid moveToStageId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct)
    {
        using (NpgsqlCommand count = DealSessionQueries.Command(session, DealSql.CountOpenDealsOfStage, organizationId.Value, stageId))
        {
            if (await count.ExecuteScalarAsync(ct).ConfigureAwait(false) is 0L)
            {
                return DealStageWriteStatus.Ok;
            }
        }

        if (moveToStageId == Guid.Empty)
        {
            return DealStageWriteStatus.MoveTargetRequired;
        }

        if (moveToStageId == stageId
            || await GetLockedAsync(session, organizationId, moveToStageId, ct).ConfigureAwait(false) is not { Archived: false })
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

    private static async Task<long> CountActiveAsync(OrganizationDbSession session, OrganizationId organizationId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealStageSql.CountActive, organizationId.Value);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
    }

    // FOR NO KEY UPDATE: it makes a deal that is being put on the step wait, and not one whose foreign keys are only re-checked.
    private static async Task<DealStageRecord?> GetLockedAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid stageId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealStageSql.GetLocked, organizationId.Value, stageId);
        IReadOnlyList<DealStageRecord> rows = await ReadAsync(cmd, ct).ConfigureAwait(false);
        return rows.Count == 0 ? null : rows[0];
    }

    private static async Task<IReadOnlyList<DealStageRecord>> ReadAsync(NpgsqlCommand cmd, CancellationToken ct)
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
                });
            }
        }

        return rows;
    }

    // Every write starts the same way: the lock of the steps, then the first ones if there are none.
    private async Task<OrganizationDbSession> OpenForWriteAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        try
        {
            await DealSessionQueries.LockStagesAsync(session, organizationId, ct).ConfigureAwait(false);
            await DealSessionQueries.InsertDefaultStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
