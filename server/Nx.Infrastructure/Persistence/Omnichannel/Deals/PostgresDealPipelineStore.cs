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

/// <summary>PostgreSQL implementation of <see cref="IDealPipelineStore"/> under forced row-level security.</summary>
public sealed class PostgresDealPipelineStore : IDealPipelineStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDealPipelineStore"/>.</summary>
    public PostgresDealPipelineStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DealPipelineRecord>> ListAsync(
        OrganizationId organizationId,
        DealActor actor,
        bool includeArchived,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            await DealSessionQueries.EnsureStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
            List<PipelineRow> rows;
            using (NpgsqlCommand cmd = DealSessionQueries.Command(session, DealPipelineSql.List, organizationId.Value, includeArchived, actor.MemberId, actor.ManagesAll))
            {
                rows = await DealSessionQueries.ReadPipelinesAsync(cmd, ct).ConfigureAwait(false);
            }

            // The archived ones come last, the latest first.
            int active = rows.Count(static p => !p.Archived);
            if (rows.Count - active > DealRules.MaxArchivedPipelinesListed)
            {
                rows.RemoveRange(active + DealRules.MaxArchivedPipelinesListed, rows.Count - active - DealRules.MaxArchivedPipelinesListed);
            }

            Dictionary<Guid, List<Guid>> members = [];
            using (NpgsqlCommand cmd = DealSessionQueries.Command(
                session,
                DealPipelineSql.ListMembers,
                organizationId.Value,
                rows.Where(p => actor.MayChange(p.OwnerMemberId)).Select(static p => p.Id).ToArray()))
            {
                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        Guid pipelineId = reader.GetGuid(0);
                        if (!members.TryGetValue(pipelineId, out List<Guid>? of))
                        {
                            members.Add(pipelineId, of = []);
                        }

                        of.Add(reader.GetGuid(1));
                    }
                }
            }

            List<DealStageRecord> stages;
            using (NpgsqlCommand cmd = DealSessionQueries.Command(session, DealStageSql.ListEvery, organizationId.Value))
            {
                stages = await DealSessionQueries.ReadStagesAsync(cmd, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            ILookup<Guid, DealStageRecord> byPipeline = stages.Where(s => includeArchived || !s.Archived).ToLookup(static s => s.PipelineId);
            return
            [
                .. rows.Select(p => new DealPipelineRecord
                {
                    Id = p.Id,
                    Name = p.Name,
                    SortOrder = p.SortOrder,
                    Archived = p.Archived,
                    OwnerMemberId = p.OwnerMemberId,
                    ForEverybody = p.ForEverybody,
                    MemberIds = members.TryGetValue(p.Id, out List<Guid>? of) ? of : [],
                    IsDefault = p.IsDefault,
                    CanUse = p.Usable && !p.Archived,
                    CanChange = actor.MayChange(p.OwnerMemberId),
                    Stages = [.. byPipeline[p.Id].Take(DealRules.MaxStagesListedPerPipeline)],
                }),
            ];
        }
    }

    /// <inheritdoc />
    public async Task<DealPipelineUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        DealActor actor,
        DealPipelineDraft draft,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession session = await this.OpenForWriteAsync(organizationId, now, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                Guid id = draft.PipelineId;
                bool forEverybody;
                Guid[] members;
                if (id == Guid.Empty)
                {
                    if (draft.Personal ? !actor.OwnsPipelines : !actor.ManagesAll)
                    {
                        return Refused(DealPipelineWriteStatus.Forbidden);
                    }

                    if (await CountAsync(session, DealPipelineSql.CountActive, [organizationId.Value], ct).ConfigureAwait(false) >= DealRules.MaxActivePipelines
                        || (draft.Personal
                            && await CountAsync(session, DealPipelineSql.CountOwned, [organizationId.Value, actor.MemberId], ct).ConfigureAwait(false) >= DealRules.MaxOwnedPipelines))
                    {
                        return Refused(DealPipelineWriteStatus.LimitReached);
                    }

                    id = Guid.CreateVersion7();
                    forEverybody = !draft.Personal && draft.ForEverybody;
                    members = draft.Personal || forEverybody ? [] : [.. draft.MemberIds.Distinct()];
                    using (NpgsqlCommand insert = new(DealPipelineSql.Insert, session.Connection, session.Transaction))
                    {
                        _ = insert.Parameters.AddWithValue(organizationId.Value);
                        _ = insert.Parameters.AddWithValue(id);
                        _ = insert.Parameters.AddWithValue(draft.Name);
                        _ = insert.Parameters.AddWithValue(draft.Personal ? actor.MemberId : Guid.Empty);
                        AddUuid(insert, draft.Personal ? actor.MemberId : null);
                        _ = insert.Parameters.AddWithValue(forEverybody);
                        _ = insert.Parameters.AddWithValue(now);
                        _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    IReadOnlyList<DefaultDealStage> defaults = DealRules.DefaultStages;
                    using NpgsqlCommand stages = DealSessionQueries.Command(
                        session,
                        DealStageSql.InsertPipelineDefaults,
                        organizationId.Value,
                        defaults.Select(static _ => Guid.CreateVersion7()).ToArray(),
                        defaults.Select(static s => s.Name).ToArray(),
                        defaults.Select(static s => (long)s.ColorArgb).ToArray(),
                        now,
                        id);
                    _ = await stages.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    if (await DealSessionQueries.ReadPipelineAsync(session, organizationId, id, actor, ct).ConfigureAwait(false) is not { } current)
                    {
                        return Refused(DealPipelineWriteStatus.NotFound);
                    }

                    if (!actor.MayChange(current.OwnerMemberId))
                    {
                        return Refused(DealPipelineWriteStatus.Forbidden);
                    }

                    // Whose pipeline it is does not change.
                    bool personal = current.OwnerMemberId != Guid.Empty;
                    forEverybody = !personal && draft.ForEverybody;
                    members = personal || forEverybody ? [] : [.. draft.MemberIds.Distinct().Order()];
                    if (current.IsDefault && !forEverybody)
                    {
                        return Refused(DealPipelineWriteStatus.IsDefault);
                    }

                    if (current.Name == draft.Name && current.ForEverybody == forEverybody
                        && members.SequenceEqual(await ReadMembersAsync(session, organizationId, id, ct).ConfigureAwait(false)))
                    {
                        await session.CommitAsync(ct).ConfigureAwait(false);
                        return new DealPipelineUpsertResult(DealPipelineWriteStatus.Ok, id);
                    }

                    // A new name is compared with those of its owner, which an erased owner's pipeline has no longer.
                    using NpgsqlCommand update = new(DealPipelineSql.Update, session.Connection, session.Transaction);
                    _ = update.Parameters.AddWithValue(organizationId.Value);
                    _ = update.Parameters.AddWithValue(id);
                    _ = update.Parameters.AddWithValue(draft.Name);
                    AddUuid(update, current.Name == draft.Name ? null : current.OwnerMemberId);
                    _ = update.Parameters.AddWithValue(forEverybody);
                    _ = update.Parameters.AddWithValue(now);
                    _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    using NpgsqlCommand delete = DealSessionQueries.Command(session, DealPipelineSql.DeleteMembers, organizationId.Value, id);
                    _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (members.Length > 0)
                {
                    using NpgsqlCommand insert = DealSessionQueries.Command(session, DealPipelineSql.InsertMembers, organizationId.Value, id, members);
                    if (await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != members.Length)
                    {
                        return Refused(DealPipelineWriteStatus.Invalid);
                    }
                }

                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit with { TargetId = id }, ct).ConfigureAwait(false);
                await session.CommitAsync(ct).ConfigureAwait(false);
                return new DealPipelineUpsertResult(DealPipelineWriteStatus.Ok, id);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return Refused(DealPipelineWriteStatus.NameConflict);
            }
        }
    }

    /// <inheritdoc />
    public async Task<DealPipelineWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        DealActor actor,
        Guid pipelineId,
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
                if (await DealSessionQueries.ReadPipelineAsync(session, organizationId, pipelineId, actor, ct).ConfigureAwait(false) is not { } current)
                {
                    return DealPipelineWriteStatus.NotFound;
                }

                if (!actor.MayChange(current.OwnerMemberId))
                {
                    return DealPipelineWriteStatus.Forbidden;
                }

                if (current.Archived == archived)
                {
                    await session.CommitAsync(ct).ConfigureAwait(false);
                    return DealPipelineWriteStatus.Ok;
                }

                if (archived && current.IsDefault)
                {
                    return DealPipelineWriteStatus.IsDefault;
                }

                if (!archived
                    && (await CountAsync(session, DealPipelineSql.CountActive, [organizationId.Value], ct).ConfigureAwait(false) >= DealRules.MaxActivePipelines
                        || (current.OwnerMemberId != Guid.Empty
                            && await CountAsync(session, DealPipelineSql.CountOwned, [organizationId.Value, current.OwnerMemberId], ct).ConfigureAwait(false) >= DealRules.MaxOwnedPipelines)))
                {
                    return DealPipelineWriteStatus.LimitReached;
                }

                // The row first: a deal that is being opened in the pipeline then waits and looks again.
                using (NpgsqlCommand set = new(DealPipelineSql.SetArchived, session.Connection, session.Transaction))
                {
                    _ = set.Parameters.AddWithValue(organizationId.Value);
                    _ = set.Parameters.AddWithValue(pipelineId);
                    _ = set.Parameters.AddWithValue(archived);
                    AddUuid(set, archived ? null : current.OwnerMemberId);
                    _ = set.Parameters.AddWithValue(now);
                    _ = await set.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (archived)
                {
                    DealPipelineWriteStatus moved = await MoveOpenDealsAsync(session, organizationId, actor, pipelineId, moveToStageId, now, audit, ct).ConfigureAwait(false);
                    if (moved != DealPipelineWriteStatus.Ok)
                    {
                        return moved;
                    }
                }

                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit with { TargetId = pipelineId }, ct).ConfigureAwait(false);
                await session.CommitAsync(ct).ConfigureAwait(false);
                return DealPipelineWriteStatus.Ok;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return DealPipelineWriteStatus.NameConflict;
            }
        }
    }

    /// <inheritdoc />
    public async Task<DealPipelineWriteStatus> ReorderAsync(
        OrganizationId organizationId,
        DealActor actor,
        IReadOnlyList<Guid> pipelineIds,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pipelineIds);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession session = await this.OpenForWriteAsync(organizationId, now, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // The first pipeline named says whose are put in order.
            if (pipelineIds.Count == 0
                || await DealSessionQueries.ReadPipelineAsync(session, organizationId, pipelineIds[0], actor, ct).ConfigureAwait(false) is not { Archived: false } first)
            {
                return DealPipelineWriteStatus.Invalid;
            }

            // Somebody else's are no group of the caller's.
            if (!actor.MayChange(first.OwnerMemberId) || (first.OwnerMemberId != Guid.Empty && first.OwnerMemberId != actor.MemberId))
            {
                return DealPipelineWriteStatus.Forbidden;
            }

            List<Guid> current = [];
            using (NpgsqlCommand list = DealSessionQueries.Command(session, DealPipelineSql.ListActiveIds, organizationId.Value))
            {
                AddUuid(list, first.OwnerMemberId == Guid.Empty ? null : first.OwnerMemberId);
                NpgsqlDataReader reader = await list.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        current.Add(reader.GetGuid(0));
                    }
                }
            }

            if (pipelineIds.Count != current.Count || !pipelineIds.ToHashSet().SetEquals(current))
            {
                return DealPipelineWriteStatus.Invalid;
            }

            if (!pipelineIds.SequenceEqual(current))
            {
                using NpgsqlCommand order = DealSessionQueries.Command(session, DealPipelineSql.Reorder, organizationId.Value, pipelineIds.ToArray(), now);
                _ = await order.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return DealPipelineWriteStatus.Ok;
        }
    }

    /// <inheritdoc />
    public async Task<DealPipelineWriteStatus> SetDefaultAsync(
        OrganizationId organizationId,
        Guid pipelineId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession session = await this.OpenForWriteAsync(organizationId, now, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DealActor anyone = new(Guid.Empty, ManagesAll: true, OwnsPipelines: false);
            if (await DealSessionQueries.ReadPipelineAsync(session, organizationId, pipelineId, anyone, ct).ConfigureAwait(false) is not { } current)
            {
                return DealPipelineWriteStatus.NotFound;
            }

            if (current.Archived || current.OwnerMemberId != Guid.Empty || !current.ForEverybody)
            {
                return DealPipelineWriteStatus.Invalid;
            }

            if (!current.IsDefault)
            {
                // Two statements: one index holds one default at a time, row by row.
                using (NpgsqlCommand clear = DealSessionQueries.Command(session, DealPipelineSql.ClearDefault, organizationId.Value, now))
                {
                    _ = await clear.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                using NpgsqlCommand set = DealSessionQueries.Command(session, DealPipelineSql.SetDefault, organizationId.Value, pipelineId, now);
                _ = await set.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit with { TargetId = pipelineId }, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return DealPipelineWriteStatus.Ok;
        }
    }

    // The open deals of an archived pipeline move to a step of another one, each with its step row.
    private static async Task<DealPipelineWriteStatus> MoveOpenDealsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        DealActor actor,
        Guid pipelineId,
        Guid moveToStageId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct)
    {
        if (await CountAsync(session, DealPipelineSql.CountOpenDeals, [organizationId.Value, pipelineId], ct).ConfigureAwait(false) == 0)
        {
            return DealPipelineWriteStatus.Ok;
        }

        // As for a single move: nobody moves a customer they do not see, and no deal stays behind in an archived pipeline.
        if (!actor.ManagesAll)
        {
            using NpgsqlCommand unseen = DealSessionQueries.Command(session, DealPipelineSql.HasUnseenOpenDeals, organizationId.Value, actor.MemberId, pipelineId);
            if (await unseen.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
            {
                return DealPipelineWriteStatus.Forbidden;
            }
        }

        if (moveToStageId == Guid.Empty)
        {
            return DealPipelineWriteStatus.MoveTargetRequired;
        }

        if (await DealSessionQueries.LockStageAsync(session, organizationId, moveToStageId, actor, ct).ConfigureAwait(false)
                is not { StageArchived: false, PipelineArchived: false } target
            || target.PipelineId == pipelineId)
        {
            return DealPipelineWriteStatus.Invalid;
        }

        if (!target.Usable)
        {
            return DealPipelineWriteStatus.Forbidden;
        }

        List<Guid> deals = [];
        using (NpgsqlCommand move = DealSessionQueries.Command(session, DealPipelineSql.MoveOpenDeals, organizationId.Value, pipelineId, moveToStageId, now))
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
        return DealPipelineWriteStatus.Ok;
    }

    private static DealPipelineUpsertResult Refused(DealPipelineWriteStatus status) => new(status, Guid.Empty);

    private static async Task<long> CountAsync(OrganizationDbSession session, string sql, object?[] parameters, CancellationToken ct)
    {
        using NpgsqlCommand cmd = DealSessionQueries.Command(session, sql, parameters);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
    }

    private static async Task<List<Guid>> ReadMembersAsync(OrganizationDbSession session, OrganizationId organizationId, Guid pipelineId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealPipelineSql.ListMembers, organizationId.Value, new[] { pipelineId });
        List<Guid> members = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                members.Add(reader.GetGuid(1));
            }
        }

        return [.. members.Order()];
    }

    private static void AddUuid(NpgsqlCommand cmd, Guid? value)
        => _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value is { } id ? id : DBNull.Value });

    // The same start as a write of the steps.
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
}
