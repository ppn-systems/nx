// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="NpgsqlDataReader"/> rows into <c>Nx.Domain.Chat</c> records.
/// </summary>
internal static class ChatDataReaderMapper
{
    public static async Task<RoomRecord> ReadRoomAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        string? name = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false) ? null : reader.GetString(3);
        string? topic = await reader.IsDBNullAsync(4, ct).ConfigureAwait(false) ? null : reader.GetString(4);
        MemberId? dmLow = await reader.IsDBNullAsync(5, ct).ConfigureAwait(false) ? null : new MemberId(reader.GetGuid(5));
        MemberId? dmHigh = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : new MemberId(reader.GetGuid(6));
        string? managedSource = await reader.IsDBNullAsync(11, ct).ConfigureAwait(false) ? null : reader.GetString(11);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(14, ct).ConfigureAwait(false);
        DateTimeOffset? archivedAt = await reader.IsDBNullAsync(15, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(15, ct).ConfigureAwait(false);

        return new RoomRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new RoomId(reader.GetGuid(1)),
            Kind = (RoomKind)reader.GetInt16(2),
            Name = name,
            Topic = topic,
            DirectLowMemberId = dmLow,
            DirectHighMemberId = dmHigh,
            LastSeq = reader.GetInt64(7),
            MetadataVersion = reader.GetInt32(8),
            MemberCount = reader.GetInt32(9),
            PostPolicy = (RoomPostPolicy)reader.GetInt16(10),
            ManagedSource = managedSource,
            LegalHold = reader.GetBoolean(12),
            CreatedBy = new MemberId(reader.GetGuid(13)),
            CreatedAt = createdAt,
            ArchivedAt = archivedAt,
        };
    }

    public static async Task<RoomMemberRecord> ReadRoomMemberAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        DateTimeOffset joinedAt = await reader.GetFieldValueAsync<DateTimeOffset>(4, ct).ConfigureAwait(false);
        DateTimeOffset? mutedUntil = await reader.IsDBNullAsync(9, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false);

        return new RoomMemberRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            RoomId = new RoomId(reader.GetGuid(1)),
            MemberId = new MemberId(reader.GetGuid(2)),
            Role = (RoomMemberRole)reader.GetInt16(3),
            JoinedAt = joinedAt,
            JoinedSeq = reader.GetInt64(5),
            LastReadSeq = reader.GetInt64(6),
            MentionCount = reader.GetInt32(7),
            NotifyLevel = (NotifyLevel)reader.GetInt16(8),
            MutedUntil = mutedUntil,
        };
    }

    public static async Task<MessageRecord> ReadMessageRowAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Guid? clientMsgId = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : reader.GetGuid(6);
        MessageId? replyTo = await reader.IsDBNullAsync(8, ct).ConfigureAwait(false) ? null : new MessageId(reader.GetGuid(8));
        string? body = await reader.IsDBNullAsync(9, ct).ConfigureAwait(false) ? null : reader.GetString(9);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false);
        DateTimeOffset? editedAt = await reader.IsDBNullAsync(12, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(12, ct).ConfigureAwait(false);
        DateTimeOffset? recalledAt = await reader.IsDBNullAsync(13, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(13, ct).ConfigureAwait(false);

        return new MessageRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new MessageId(reader.GetGuid(1)),
            RoomId = new RoomId(reader.GetGuid(2)),
            RoomSeq = reader.GetInt64(3),
            ModSeq = reader.GetInt64(4),
            SenderId = new MemberId(reader.GetGuid(5)),
            ClientMessageId = clientMsgId,
            Kind = (MessageKind)reader.GetInt16(7),
            ReplyToMessageId = replyTo,
            Body = recalledAt is not null ? null : body,
            MentionAll = reader.GetBoolean(10),
            CreatedAt = createdAt,
            EditedAt = editedAt,
            RecalledAt = recalledAt,
        };
    }
}
