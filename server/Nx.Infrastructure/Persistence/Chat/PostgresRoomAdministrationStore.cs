// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>PostgreSQL implementation of <see cref="IRoomAdministrationStore"/>.</summary>
public sealed class PostgresRoomAdministrationStore : IRoomAdministrationStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoomAdministrationStore"/>.</summary>
    public PostgresRoomAdministrationStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AdministeredRoomRecord>> ListRoomsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        AdministeredRoomQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomAdministrationSql.ListRooms);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(callerId.Value);
            // NULL asks for both channel kinds.
            _ = first.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Smallint,
                Value = query.Kind switch
                {
                    AdministeredRoomKindFilter.Public => (short)RoomKind.PublicChannel,
                    AdministeredRoomKindFilter.Private => (short)RoomKind.PrivateChannel,
                    AdministeredRoomKindFilter.Any => DBNull.Value,
                    _ => DBNull.Value,
                },
            });
            _ = first.Parameters.AddWithValue(query.NameQuery);
            _ = first.Parameters.AddWithValue(query.Filter.HasFlag(AdministeredRoomFilter.WithoutOwner));
            _ = first.Parameters.AddWithValue(query.Filter.HasFlag(AdministeredRoomFilter.Inactive));
            _ = first.Parameters.AddWithValue(query.InactiveBefore);
            _ = first.Parameters.AddWithValue(query.Filter.HasFlag(AdministeredRoomFilter.Closed));
            _ = first.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Uuid,
                Value = query.AfterRoomId.IsEmpty ? DBNull.Value : query.AfterRoomId.Value,
            });
            _ = first.Parameters.AddWithValue((long)query.Limit + 1);

            List<AdministeredRoomRecord> rooms = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rooms.Add(new AdministeredRoomRecord
                    {
                        RoomId = new RoomId(reader.GetGuid(0)),
                        Kind = (RoomKind)reader.GetInt16(1),
                        Name = reader.GetString(2),
                        MemberCount = reader.GetInt32(3),
                        OwnerCount = reader.GetInt32(4),
                        OwnerNames = await reader.IsDBNullAsync(5, ct).ConfigureAwait(false)
                            ? []
                            : await reader.GetFieldValueAsync<string[]>(5, ct).ConfigureAwait(false),
                        LastActivityAt = await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
                        CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false),
                        IsClosed = reader.GetBoolean(8),
                        IsManaged = reader.GetBoolean(9),
                        HasLegalHold = reader.GetBoolean(10),
                        IsCallerMember = reader.GetBoolean(11),
                    });
                }
            }

            return rooms;
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members)> ListMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        MemberId afterMemberId,
        int limit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            RoomRecord? room = await ReadRoomAsync(session, RoomAdministrationSql.GetRoom, organizationId, roomId, ct).ConfigureAwait(false);
            OpStatus access = RoomAdministrationPolicy.ResolveRoom(room);
            if (access != OpStatus.Ok)
            {
                return (access, []);
            }

            List<RoomMemberSummaryRecord> members = [];
            using (NpgsqlCommand cmd = new(RoomAdministrationSql.ListMembers, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(roomId.Value);
                _ = cmd.Parameters.AddWithValue(afterMemberId.Value);
                _ = cmd.Parameters.AddWithValue((long)limit + 1);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        Guid? avatar = await reader.ReadNullableGuidAsync(3, ct).ConfigureAwait(false);
                        members.Add(new RoomMemberSummaryRecord
                        {
                            MemberId = new MemberId(reader.GetGuid(0)),
                            DisplayName = reader.GetString(1),
                            Role = (RoomMemberRole)reader.GetInt16(2),
                            AvatarObjectId = avatar is { } value ? new StorageObjectId(value) : null,
                            JoinedAt = await reader.GetFieldValueAsync<DateTimeOffset>(4, ct).ConfigureAwait(false),
                        });
                    }
                }
            }

            // Every page, not only the first: a cursor the caller makes up would otherwise read the list unrecorded.
            if (room!.Kind == RoomKind.PrivateChannel)
            {
                await AuditAsync(session, organizationId, actorId, AuditAction.PrivateRoomMembersViewed, roomId, null, nowUtc, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return (OpStatus.Ok, members);
        }
    }

    /// <inheritdoc />
    public async Task<AdministeredRoomChange> SetRoleAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        MemberId targetId,
        RoomMemberRole role,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            RoomRecord? room = await ReadRoomAsync(session, RoomAdministrationSql.LockRoom, organizationId, roomId, ct).ConfigureAwait(false);
            RoomMemberRecord? target = await ReadMemberAsync(session, organizationId, roomId, targetId, ct).ConfigureAwait(false);
            OpStatus access = RoomAdministrationPolicy.ResolveSetRole(room, target, role);
            if (access != OpStatus.Ok)
            {
                return AdministeredRoomChange.Refused(access);
            }

            if (!RoomAdministrationPolicy.ChangesRole(target!.Role, role))
            {
                return new AdministeredRoomChange { Status = OpStatus.Ok, MetadataVersion = room!.MetadataVersion };
            }

            if (role == RoomMemberRole.Owner && RoomAdministrationPolicy.RaisesHistoryFloor(room!))
            {
                await RaiseHistoryFloorAsync(session, organizationId, roomId, ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand cmd = new(RoomModerationSql.UpdateRoomMemberRole, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(roomId.Value);
                _ = cmd.Parameters.AddWithValue(targetId.Value);
                _ = cmd.Parameters.AddWithValue((short)role);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            MessageRecord message = await AppendEventAsync(
                session,
                organizationId,
                roomId,
                actorId,
                role == RoomMemberRole.Owner ? RoomSystemEventCodes.AdministratorAppointedOwner : RoomSystemEventCodes.AdministratorRemovedOwner,
                nowUtc,
                ct).ConfigureAwait(false);
            await AuditAsync(session, organizationId, actorId, AuditAction.RoomRoleChangedByAdministrator, roomId, targetId, nowUtc, ct, RoleDetail(role))
                .ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new AdministeredRoomChange { Status = OpStatus.Ok, MetadataVersion = room!.MetadataVersion, Affected = [targetId], Event = message };
        }
    }

    /// <inheritdoc />
    public async Task<AdministeredRoomChange> AddMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        IReadOnlyList<MemberId> memberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            RoomRecord? room = await ReadRoomAsync(session, RoomAdministrationSql.LockRoom, organizationId, roomId, ct).ConfigureAwait(false);
            OpStatus access = RoomAdministrationPolicy.ResolveAddMembers(room, actorId, [.. memberIds]);
            if (access != OpStatus.Ok)
            {
                return AdministeredRoomChange.Refused(access);
            }

            List<RoomMemberRecord> records = new(memberIds.Count);
            foreach (MemberId memberId in memberIds)
            {
                records.Add(new RoomMemberRecord
                {
                    OrganizationId = organizationId,
                    RoomId = roomId,
                    MemberId = memberId,
                    Role = RoomMemberRole.Member,
                    JoinedAt = nowUtc,
                    JoinedSeq = room!.LastSeq,
                    LastReadSeq = 0,
                    NotifyLevel = NotifyLevel.Default,
                });
            }

            // Raised before the insert, which reads it. Nothing commits when nobody turns out to be new.
            if (RoomAdministrationPolicy.RaisesHistoryFloor(room!))
            {
                await RaiseHistoryFloorAsync(session, organizationId, roomId, ct).ConfigureAwait(false);
            }

            List<ClosedRoomInvitation> settled = [];
            List<MemberId> added = await ChatSessionQueries
                .InsertRoomMembersCoreAsync(session, organizationId, roomId, records, ct, settled)
                .ConfigureAwait(false);
            if (added.Count == 0)
            {
                return new AdministeredRoomChange { Status = OpStatus.Ok, MetadataVersion = room!.MetadataVersion };
            }

            using (NpgsqlCommand cmd = new(RoomMembershipSql.IncrementRoomMemberCount, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(roomId.Value);
                _ = cmd.Parameters.AddWithValue(added.Count);
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            MessageRecord message = await AppendEventAsync(
                session, organizationId, roomId, actorId, RoomSystemEventCodes.AdministratorAddedMembers, nowUtc, ct).ConfigureAwait(false);
            foreach (MemberId memberId in added)
            {
                await AuditAsync(session, organizationId, actorId, AuditAction.RoomMemberAddedByAdministrator, roomId, memberId, nowUtc, ct)
                    .ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new AdministeredRoomChange
            {
                Status = OpStatus.Ok,
                MetadataVersion = room!.MetadataVersion,
                Affected = added,
                Event = message,
                SettledInvitations = settled,
            };
        }
    }

    /// <inheritdoc />
    public async Task<AdministeredRoomChange> RemoveMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        MemberId targetId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            RoomRecord? room = await ReadRoomAsync(session, RoomAdministrationSql.LockRoom, organizationId, roomId, ct).ConfigureAwait(false);
            OpStatus access = RoomAdministrationPolicy.ResolveRemoveMember(room, actorId, targetId);
            if (access != OpStatus.Ok)
            {
                return AdministeredRoomChange.Refused(access);
            }

            (bool removed, RoomInvitationId cancelled) = await ChatSessionQueries
                .RemoveRoomMemberCoreAsync(session, organizationId, roomId, targetId, ct)
                .ConfigureAwait(false);
            if (!removed)
            {
                return AdministeredRoomChange.Refused(OpStatus.NotFound);
            }

            MessageRecord message = await AppendEventAsync(
                session, organizationId, roomId, actorId, RoomSystemEventCodes.AdministratorRemovedMember, nowUtc, ct).ConfigureAwait(false);
            await AuditAsync(session, organizationId, actorId, AuditAction.RoomMemberRemovedByAdministrator, roomId, targetId, nowUtc, ct)
                .ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new AdministeredRoomChange
            {
                Status = OpStatus.Ok,
                MetadataVersion = room!.MetadataVersion,
                Affected = [targetId],
                Event = message,
                CancelledInvitationId = cancelled,
            };
        }
    }

    /// <inheritdoc />
    public async Task<AdministeredRoomChange> SetClosedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        bool isClosed,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            RoomRecord? room = await ReadRoomAsync(session, RoomAdministrationSql.LockRoom, organizationId, roomId, ct).ConfigureAwait(false);
            OpStatus access = RoomAdministrationPolicy.ResolveSetClosed(room);
            if (access != OpStatus.Ok)
            {
                return AdministeredRoomChange.Refused(access);
            }

            if ((room!.ClosedAt is not null) == isClosed)
            {
                return new AdministeredRoomChange { Status = OpStatus.Ok, MetadataVersion = room.MetadataVersion };
            }

            using (NpgsqlCommand cmd = new(RoomAdministrationSql.SetClosed, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(roomId.Value);
                _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = isClosed ? nowUtc : DBNull.Value });
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            MessageRecord message = await AppendEventAsync(
                session,
                organizationId,
                roomId,
                actorId,
                isClosed ? RoomSystemEventCodes.AdministratorClosedRoom : RoomSystemEventCodes.AdministratorReopenedRoom,
                nowUtc,
                ct).ConfigureAwait(false);
            await AuditAsync(session, organizationId, actorId, AuditAction.RoomClosedStateChanged, roomId, null, nowUtc, ct, ClosedDetail(isClosed))
                .ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new AdministeredRoomChange { Status = OpStatus.Ok, MetadataVersion = room.MetadataVersion + 1, Event = message };
        }
    }

    private static async Task RaiseHistoryFloorAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoomAdministrationSql.RaiseHistoryFloor, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static string RoleDetail(RoomMemberRole role) => role == RoomMemberRole.Owner ? """{"owner":1}""" : """{"owner":0}""";

    private static string ClosedDetail(bool isClosed) => isClosed ? """{"closed":1}""" : """{"closed":0}""";

    private static Task AuditAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MemberId actorId,
        AuditAction action,
        RoomId roomId,
        MemberId? targetId,
        DateTimeOffset nowUtc,
        CancellationToken ct,
        string? detailJson = null)
        => AuditLogWriter.InsertAuditLogAsync(
            session,
            organizationId,
            AuditLogEntry.Create(
                organizationId,
                actorId,
                action,
                nowUtc,
                targetMemberId: targetId,
                detailJson: detailJson,
                targetKind: AuditTargetKind.Room,
                targetId: roomId.Value),
            ct);

    private static async Task<RoomRecord?> ReadRoomAsync(
        OrganizationDbSession session,
        string sql,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false)
                : null;
        }
    }

    private static async Task<RoomMemberRecord?> ReadMemberAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoomMembershipSql.GetRoomMember, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(memberId.Value);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? await ChatDataReaderMapper.ReadRoomMemberAsync(reader, ct).ConfigureAwait(false)
                : null;
        }
    }

    // The room row is locked already; the sequence, the row and the change commit together.
    private static async Task<MessageRecord> AppendEventAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        string code,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        MessageId messageId = MessageId.NewVersion7();
        using NpgsqlCommand cmd = new(RoomMessageAppendSql.AllocateSeqAndInsertMessage, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(messageId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(actorId.Value);
        _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = DBNull.Value });
        _ = cmd.Parameters.AddWithValue((short)MessageKind.System);
        _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = DBNull.Value });
        _ = cmd.Parameters.AddWithValue(code);
        _ = cmd.Parameters.AddWithValue(false);
        _ = cmd.Parameters.AddWithValue(nowUtc);
        _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = DBNull.Value });
        _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = DBNull.Value });
        _ = cmd.Parameters.AddWithValue(string.Empty);
        _ = cmd.Parameters.AddWithValue(string.Empty);
        _ = cmd.Parameters.AddWithValue(0L);
        _ = cmd.Parameters.AddWithValue(0);
        _ = cmd.Parameters.AddWithValue(0);

        long seq = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        return new MessageRecord
        {
            OrganizationId = organizationId,
            Id = messageId,
            RoomId = roomId,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = actorId,
            Kind = MessageKind.System,
            Body = code,
            CreatedAt = nowUtc,
        };
    }
}
