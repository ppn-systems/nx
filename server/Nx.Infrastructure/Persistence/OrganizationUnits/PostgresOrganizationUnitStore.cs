// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Organizations;
using Nx.Infrastructure.Persistence.Chat;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.OrganizationUnits;

/// <summary>
/// PostgreSQL implementation of <see cref="IOrganizationUnitStore"/>. Every mutation is a single transaction under forced row-level security;
/// lock order is always the <c>organization_unit</c> row, then its <c>room</c> row, then <c>member</c> rows <c>FOR SHARE</c> ordered by id, so concurrent mutations cannot deadlock.
/// </summary>
public sealed class PostgresOrganizationUnitStore : IOrganizationUnitStore
{
    private const string UnitNameIndex = "ux_organization_unit_name";

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresOrganizationUnitStore"/>.</summary>
    public PostgresOrganizationUnitStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationUnitRecord>> ListUnitsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<OrganizationUnitRecord> units = [];
            using NpgsqlCommand cmd = new(OrganizationUnitSql.ListUnits, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    units.Add(new OrganizationUnitRecord(
                        organizationId,
                        reader.GetGuid(0),
                        (OrganizationUnitKind)reader.GetInt16(1),
                        reader.GetString(2),
                        new RoomId(reader.GetGuid(3)),
                        reader.GetInt32(4)));
                }
            }

            return units;
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<MemberId> MemberIds)> ListUnitMembersAsync(
        OrganizationId organizationId,
        Guid unitId,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            {
                using NpgsqlCommand exists = new(OrganizationUnitSql.UnitExists, db.Connection, db.Transaction);
                _ = exists.Parameters.AddWithValue(organizationId.Value);
                _ = exists.Parameters.AddWithValue(unitId);
                if (await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return (OpStatus.NotFound, []);
                }
            }

            List<MemberId> ids = await ReadMemberIdsAsync(db, OrganizationUnitSql.ListUnitMemberIds, organizationId.Value, unitId, ct).ConfigureAwait(false);
            return (OpStatus.Ok, ids);
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationUnitMutationOutcome> CreateUnitAsync(
        OrganizationId organizationId,
        MemberId actorId,
        OrganizationUnitKind kind,
        string name,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Guid unitId = Guid.CreateVersion7();
        RoomId roomId = RoomId.NewVersion7();

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            try
            {
                {
                    using NpgsqlCommand roomCmd = new(OrganizationUnitSql.InsertManagedRoom, db.Connection, db.Transaction);
                    _ = roomCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = roomCmd.Parameters.AddWithValue(roomId.Value);
                    _ = roomCmd.Parameters.AddWithValue(name);
                    _ = roomCmd.Parameters.AddWithValue(OrganizationUnitRules.ManagedSourceFor(kind));
                    _ = roomCmd.Parameters.AddWithValue(actorId.Value);
                    _ = roomCmd.Parameters.AddWithValue(nowUtc);
                    _ = roomCmd.Parameters.AddWithValue((short)RoomKind.PrivateChannel);
                    _ = roomCmd.Parameters.AddWithValue((short)RoomPostPolicy.AllMembers);
                    _ = await roomCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                {
                    using NpgsqlCommand unitCmd = new(OrganizationUnitSql.InsertUnit, db.Connection, db.Transaction);
                    _ = unitCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = unitCmd.Parameters.AddWithValue(unitId);
                    _ = unitCmd.Parameters.AddWithValue((short)kind);
                    _ = unitCmd.Parameters.AddWithValue(name);
                    _ = unitCmd.Parameters.AddWithValue(roomId.Value);
                    _ = unitCmd.Parameters.AddWithValue(actorId.Value);
                    _ = unitCmd.Parameters.AddWithValue(nowUtc);
                    _ = await unitCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == UnitNameIndex)
            {
                // The whole transaction (including the room insert) rolls back on dispose: no orphan room.
                return OrganizationUnitMutationOutcome.Failed(OpStatus.Conflict);
            }

            await AuditLogWriter.InsertAuditLogAsync(
                db,
                organizationId,
                AuditLogEntry.Create(
                    organizationId,
                    actorId,
                    AuditAction.OrganizationUnitCreated,
                    nowUtc,
                    detailJson: string.Create(CultureInfo.InvariantCulture, $"{{\"kind\":{(int)kind}}}"),
                    targetKind: AuditTargetKind.OrganizationUnit,
                    targetId: unitId),
                ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, roomId, 0, 0, [], [], [], 1);
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationUnitMutationOutcome> RenameUnitAsync(
        OrganizationId organizationId,
        MemberId actorId,
        Guid unitId,
        string name,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            (RoomId RoomId, string Name)? unit = await LockUnitAsync(db, organizationId, unitId, ct).ConfigureAwait(false);
            if (unit is null)
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.NotFound);
            }

            RoomId roomId = unit.Value.RoomId;
            if (string.Equals(unit.Value.Name, name, StringComparison.Ordinal))
            {
                return new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, roomId, 0, 0, [], [], [], 0);
            }

            if (await ChatSessionQueries.LockRoomForMembershipChangeAsync(db, organizationId, roomId, ct).ConfigureAwait(false) is null)
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.NotFound);
            }

            try
            {
                using NpgsqlCommand renameCmd = new(OrganizationUnitSql.RenameUnit, db.Connection, db.Transaction);
                _ = renameCmd.Parameters.AddWithValue(organizationId.Value);
                _ = renameCmd.Parameters.AddWithValue(unitId);
                _ = renameCmd.Parameters.AddWithValue(name);
                _ = renameCmd.Parameters.AddWithValue(nowUtc);
                _ = await renameCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == UnitNameIndex)
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.Conflict);
            }

            int metaVer;
            {
                using NpgsqlCommand roomCmd = new(OrganizationUnitSql.RenameRoom, db.Connection, db.Transaction);
                _ = roomCmd.Parameters.AddWithValue(organizationId.Value);
                _ = roomCmd.Parameters.AddWithValue(roomId.Value);
                _ = roomCmd.Parameters.AddWithValue(name);
                metaVer = Convert.ToInt32(await roomCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
            }

            List<MemberId> members = await ReadMemberIdsAsync(db, OrganizationUnitSql.ListRoomMemberIds, organizationId.Value, roomId.Value, ct).ConfigureAwait(false);
            await AuditLogWriter.InsertAuditLogAsync(
                db,
                organizationId,
                AuditLogEntry.Create(
                    organizationId,
                    actorId,
                    AuditAction.OrganizationUnitUpdated,
                    nowUtc,
                    targetKind: AuditTargetKind.OrganizationUnit,
                    targetId: unitId),
                ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, roomId, 0, 0, [], [], members, metaVer);
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationUnitMutationOutcome> ChangeUnitMembersAsync(
        OrganizationId organizationId,
        MemberId actorId,
        Guid unitId,
        IReadOnlyList<MemberId> addMemberIds,
        IReadOnlyList<MemberId> removeMemberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(addMemberIds);
        ArgumentNullException.ThrowIfNull(removeMemberIds);

        Guid[] toAdd = DistinctValues(addMemberIds);
        Guid[] toRemove = DistinctValues(removeMemberIds);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            (RoomId RoomId, string Name)? unit = await LockUnitAsync(db, organizationId, unitId, ct).ConfigureAwait(false);
            if (unit is null)
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.NotFound);
            }

            RoomId roomId = unit.Value.RoomId;
            (long lastSeq, bool isClosed)? lockedRoom = await ChatSessionQueries
                .LockRoomForMembershipChangeAsync(db, organizationId, roomId, ct)
                .ConfigureAwait(false);
            if (lockedRoom is null)
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.NotFound);
            }

            if (toAdd.Length > 0)
            {
                using NpgsqlCommand countCmd = new(OrganizationUnitSql.CountAcceptableMembers, db.Connection, db.Transaction);
                _ = countCmd.Parameters.AddWithValue(organizationId.Value);
                _ = countCmd.Parameters.Add(UuidArray(toAdd));
                _ = countCmd.Parameters.AddWithValue(unitId);
                int acceptable = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
                if (acceptable != toAdd.Length)
                {
                    return OrganizationUnitMutationOutcome.Failed(OpStatus.Invalid);
                }
            }

            int removed;
            {
                using NpgsqlCommand dropCmd = new(OrganizationUnitSql.DeleteAssignments, db.Connection, db.Transaction);
                _ = dropCmd.Parameters.AddWithValue(organizationId.Value);
                _ = dropCmd.Parameters.AddWithValue(unitId);
                _ = dropCmd.Parameters.Add(UuidArray(toRemove));
                removed = await CountReturnedAsync(dropCmd, ct).ConfigureAwait(false);
            }

            int added;
            {
                using NpgsqlCommand addCmd = new(OrganizationUnitSql.InsertAssignments, db.Connection, db.Transaction);
                _ = addCmd.Parameters.AddWithValue(organizationId.Value);
                _ = addCmd.Parameters.AddWithValue(unitId);
                _ = addCmd.Parameters.Add(UuidArray(toAdd));
                _ = addCmd.Parameters.AddWithValue(actorId.Value);
                _ = addCmd.Parameters.AddWithValue(nowUtc);
                added = await CountReturnedAsync(addCmd, ct).ConfigureAwait(false);
            }

            // The cap holds for the resulting set, judged here under the unit's row lock; returning rolls everything back.
            if (added > 0)
            {
                using NpgsqlCommand sizeCmd = new(OrganizationUnitSql.CountUnitMembers, db.Connection, db.Transaction);
                _ = sizeCmd.Parameters.AddWithValue(organizationId.Value);
                _ = sizeCmd.Parameters.AddWithValue(unitId);
                int size = Convert.ToInt32(await sizeCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
                if (size > OrganizationUnitRules.MaxAssignedMembers)
                {
                    return OrganizationUnitMutationOutcome.Failed(OpStatus.Invalid);
                }
            }

            List<MemberId> roomAdded = [];
            List<MemberId> roomRemoved = [];
            List<ClosedRoomInvitation> closed = [];
            using (NpgsqlBatch reconcile = new(db.Connection, db.Transaction))
            {
                NpgsqlBatchCommand Append(string sql)
                {
                    NpgsqlBatchCommand command = new(sql);
                    _ = command.Parameters.AddWithValue(organizationId.Value);
                    _ = command.Parameters.AddWithValue(unitId);
                    _ = command.Parameters.AddWithValue(roomId.Value);
                    reconcile.BatchCommands.Add(command);
                    return command;
                }

                _ = Append(OrganizationUnitSql.ReconcileSettleRoomInvitations).Parameters.AddWithValue(nowUtc);
                NpgsqlBatchCommand insert = Append(OrganizationUnitSql.ReconcileInsertRoomMembers);
                _ = insert.Parameters.AddWithValue(nowUtc);
                _ = insert.Parameters.AddWithValue(lockedRoom.Value.lastSeq);
                _ = Append(OrganizationUnitSql.ReconcileCancelRoomInvitations).Parameters.AddWithValue(nowUtc);
                _ = Append(OrganizationUnitSql.ReconcileDeleteRoomMembers);

                // One result set per statement, in the order appended.
                NpgsqlDataReader reader = await reconcile.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    await ChatSessionQueries.ReadClosedInvitationsAsync(reader, closed, ct).ConfigureAwait(false);
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    await ReadIdsAsync(reader, roomAdded, ct).ConfigureAwait(false);
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    await ChatSessionQueries.ReadClosedInvitationsAsync(reader, closed, ct).ConfigureAwait(false);
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    await ReadIdsAsync(reader, roomRemoved, ct).ConfigureAwait(false);
                }
            }

            // Absolute recount (not +n): a repeat is a no-op and drift self-heals. No room_seq and no meta_ver change for membership.
            {
                using NpgsqlCommand countRoomCmd = new(OrganizationUnitSql.RecountRoomMembers, db.Connection, db.Transaction);
                _ = countRoomCmd.Parameters.AddWithValue(organizationId.Value);
                _ = countRoomCmd.Parameters.AddWithValue(roomId.Value);
                _ = await countRoomCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (added + removed + roomAdded.Count + roomRemoved.Count > 0)
            {
                await AuditLogWriter.InsertAuditLogAsync(
                    db,
                    organizationId,
                    AuditLogEntry.Create(
                        organizationId,
                        actorId,
                        AuditAction.OrganizationUnitMembersChanged,
                        nowUtc,
                        detailJson: string.Create(CultureInfo.InvariantCulture, $"{{\"added\":{added},\"removed\":{removed},\"roomAdded\":{roomAdded.Count},\"roomRemoved\":{roomRemoved.Count}}}"),
                        targetKind: AuditTargetKind.OrganizationUnit,
                        targetId: unitId),
                    ct).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, roomId, added, removed, roomAdded, roomRemoved, [], 0) { ClosedInvitations = closed };
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationUnitMutationOutcome> DeleteUnitAsync(
        OrganizationId organizationId,
        MemberId actorId,
        Guid unitId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            (RoomId RoomId, string Name)? unit = await LockUnitAsync(db, organizationId, unitId, ct).ConfigureAwait(false);
            if (unit is null)
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.NotFound);
            }

            RoomId roomId = unit.Value.RoomId;
            if (await ChatSessionQueries.LockRoomForMembershipChangeAsync(db, organizationId, roomId, ct).ConfigureAwait(false) is null)
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.NotFound);
            }

            List<MemberId> members = await ReadMemberIdsAsync(db, OrganizationUnitSql.ListRoomMemberIds, organizationId.Value, roomId.Value, ct).ConfigureAwait(false);

            // The room is archived, never deleted: rows, messages and managed_source stay so users still cannot leave or delete it.
            {
                using NpgsqlCommand archiveCmd = new(RoomModerationSql.ArchiveRoom, db.Connection, db.Transaction);
                _ = archiveCmd.Parameters.AddWithValue(organizationId.Value);
                _ = archiveCmd.Parameters.AddWithValue(roomId.Value);
                _ = archiveCmd.Parameters.AddWithValue(nowUtc);
                _ = await archiveCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            {
                using NpgsqlCommand deleteCmd = new(OrganizationUnitSql.DeleteUnit, db.Connection, db.Transaction);
                _ = deleteCmd.Parameters.AddWithValue(organizationId.Value);
                _ = deleteCmd.Parameters.AddWithValue(unitId);
                _ = await deleteCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditLogWriter.InsertAuditLogAsync(
                db,
                organizationId,
                AuditLogEntry.Create(
                    organizationId,
                    actorId,
                    AuditAction.OrganizationUnitDeleted,
                    nowUtc,
                    targetKind: AuditTargetKind.OrganizationUnit,
                    targetId: unitId),
                ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, roomId, 0, 0, [], [], members, 0);
        }
    }

    private static Guid[] DistinctValues(IReadOnlyList<MemberId> memberIds)
    {
        HashSet<Guid> distinct = new(memberIds.Count);
        for (int i = 0; i < memberIds.Count; i++)
        {
            _ = distinct.Add(memberIds[i].Value);
        }

        return [.. distinct];
    }

    private static NpgsqlParameter UuidArray(Guid[] values)
        => new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = values };

    private static async Task<(RoomId RoomId, string Name)?> LockUnitAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        Guid unitId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OrganizationUnitSql.LockUnit, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(unitId);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            return (new RoomId(reader.GetGuid(0)), reader.GetString(1));
        }
    }

    private static async Task<List<MemberId>> ReadMemberIdsAsync(
        OrganizationDbSession db,
        string sql,
        Guid organizationId,
        Guid second,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId);
        _ = cmd.Parameters.AddWithValue(second);
        return await ReadReturnedIdsAsync(cmd, ct).ConfigureAwait(false);
    }

    private static async Task<List<MemberId>> ReadReturnedIdsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        List<MemberId> ids = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            await ReadIdsAsync(reader, ids, ct).ConfigureAwait(false);
        }

        return ids;
    }

    private static async Task ReadIdsAsync(NpgsqlDataReader reader, List<MemberId> ids, CancellationToken ct)
    {
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            ids.Add(new MemberId(reader.GetGuid(0)));
        }
    }

    private static async Task<int> CountReturnedAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        int count = 0;
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                count++;
            }
        }

        return count;
    }
}
