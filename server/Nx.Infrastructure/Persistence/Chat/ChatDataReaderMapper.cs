// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;
using Nx.Infrastructure.Persistence.Chat.Rooms;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>
/// Maps <see cref="NpgsqlDataReader"/> rows into <c>Nx.Domain.Chat</c> records.
/// </summary>
internal static class ChatDataReaderMapper
{
    public static async Task<RoomRecord> ReadRoomAsync(NpgsqlDataReader reader, CancellationToken ct, int ordinalOffset = 0)
    {
        string? name = await reader.ReadNullableStringAsync(ordinalOffset + 3, ct).ConfigureAwait(false);
        string? topic = await reader.ReadNullableStringAsync(ordinalOffset + 4, ct).ConfigureAwait(false);
        string? managedSource = await reader.ReadNullableStringAsync(ordinalOffset + 11, ct).ConfigureAwait(false);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(ordinalOffset + 13, ct).ConfigureAwait(false);
        DateTimeOffset? archivedAt = await reader.ReadNullableDateTimeOffsetAsync(ordinalOffset + 14, ct).ConfigureAwait(false);
        DateTimeOffset? closedAt = await reader.ReadNullableDateTimeOffsetAsync(ordinalOffset + 21, ct).ConfigureAwait(false);
        Guid? avatarGuid = await reader.ReadNullableGuidAsync(ordinalOffset + 15, ct).ConfigureAwait(false);

        return new RoomRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(ordinalOffset + 0)),
            Id = new RoomId(reader.GetGuid(ordinalOffset + 1)),
            Kind = (RoomKind)reader.GetInt16(ordinalOffset + 2),
            Name = name,
            Topic = topic,
            LastSeq = reader.GetInt64(ordinalOffset + 7),
            MetadataVersion = reader.GetInt32(ordinalOffset + 8),
            MemberCount = reader.GetInt32(ordinalOffset + 9),
            PostPolicy = (RoomPostPolicy)reader.GetInt16(ordinalOffset + 10),
            ManagedSource = managedSource,
            CreatedBy = new MemberId(reader.GetGuid(ordinalOffset + 12)),
            CreatedAt = createdAt,
            ArchivedAt = archivedAt,
            AvatarObjectId = avatarGuid is { } av ? new StorageObjectId(av) : null,
            MemberPermissions = (RoomMemberPermissions)reader.GetInt32(ordinalOffset + 16),
            HighlightAdminMessages = reader.GetBoolean(ordinalOffset + 17),
            AllowNewMemberHistory = reader.GetBoolean(ordinalOffset + 18),
            DisappearingSeconds = reader.GetInt32(ordinalOffset + 19),
            IsSharingBlocked = reader.GetBoolean(ordinalOffset + 20),
            ClosedAt = closedAt,
        };
    }

    public static async Task<RoomMemberRecord> ReadRoomMemberAsync(NpgsqlDataReader reader, CancellationToken ct, int ordinalOffset = 0)
    {
        DateTimeOffset joinedAt = await reader.GetFieldValueAsync<DateTimeOffset>(ordinalOffset + 4, ct).ConfigureAwait(false);
        DateTimeOffset? mutedUntil = await reader.ReadNullableDateTimeOffsetAsync(ordinalOffset + 9, ct).ConfigureAwait(false);
        DateTimeOffset? pinnedAt = await reader.ReadNullableDateTimeOffsetAsync(ordinalOffset + 11, ct).ConfigureAwait(false);

        return new RoomMemberRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(ordinalOffset + 0)),
            RoomId = new RoomId(reader.GetGuid(ordinalOffset + 1)),
            MemberId = new MemberId(reader.GetGuid(ordinalOffset + 2)),
            Role = (RoomMemberRole)reader.GetInt16(ordinalOffset + 3),
            JoinedAt = joinedAt,
            JoinedSeq = reader.GetInt64(ordinalOffset + 5),
            LastReadSeq = reader.GetInt64(ordinalOffset + 6),
            MentionCount = reader.GetInt32(ordinalOffset + 7),
            NotifyLevel = (NotifyLevel)reader.GetInt16(ordinalOffset + 8),
            MutedUntil = mutedUntil,
            IsPinned = reader.GetBoolean(ordinalOffset + 10),
            PinnedAt = pinnedAt,
            IsHidden = reader.GetBoolean(ordinalOffset + 12),
            ClearedBeforeSeq = reader.GetInt64(ordinalOffset + 13),
        };
    }

    public static async Task<RoomWithMembership> ReadRoomWithMembershipAsync(NpgsqlDataReader reader, CancellationToken ct, int ordinalOffset = 0)
    {
        RoomRecord room = await ReadRoomAsync(reader, ct, ordinalOffset).ConfigureAwait(false);
        bool hasMembership = !await reader.IsDBNullAsync(ordinalOffset + RoomColumnCount + 2, ct).ConfigureAwait(false);
        RoomMemberRecord? membership = hasMembership
            ? await ReadRoomMemberAsync(reader, ct, ordinalOffset + RoomColumnCount).ConfigureAwait(false)
            : null;
        return new RoomWithMembership(room, membership);
    }

    private const int RoomColumnCount = 22;

    /// <summary>Reads one row of <see cref="RoomAccessSql.GetRoomActor"/>.</summary>
    public static async Task<RoomActorRead> ReadRoomActorAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        const int roomOffset = 3;
        bool receiptsEnabled = !await reader.IsDBNullAsync(2, ct).ConfigureAwait(false) && reader.GetBoolean(2);
        RoomWithMembership? room = await reader.IsDBNullAsync(roomOffset + 1, ct).ConfigureAwait(false)
            ? null
            : await ReadRoomWithMembershipAsync(reader, ct, roomOffset).ConfigureAwait(false);
        return new RoomActorRead((MemberStatus)reader.GetInt16(0), reader.GetString(1), room, receiptsEnabled);
    }

    public static async Task<MessageRecord> ReadMessageRowAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Guid? clientMsgId = await reader.ReadNullableGuidAsync(6, ct).ConfigureAwait(false);
        Guid? replyToGuid = await reader.ReadNullableGuidAsync(8, ct).ConfigureAwait(false);
        string? body = await reader.ReadNullableStringAsync(9, ct).ConfigureAwait(false);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false);
        DateTimeOffset? editedAt = await reader.ReadNullableDateTimeOffsetAsync(12, ct).ConfigureAwait(false);
        DateTimeOffset? recalledAt = await reader.ReadNullableDateTimeOffsetAsync(13, ct).ConfigureAwait(false);
        DateTimeOffset? pinnedAt = await reader.ReadNullableDateTimeOffsetAsync(14, ct).ConfigureAwait(false);
        DateTimeOffset? expiresAt = await reader.ReadNullableDateTimeOffsetAsync(15, ct).ConfigureAwait(false);
        Guid? attachmentGuid = await reader.ReadNullableGuidAsync(16, ct).ConfigureAwait(false);
        bool fileRemoved = recalledAt is null && reader.GetBoolean(22);
        bool noFile = recalledAt is not null || fileRemoved;
        if (fileRemoved && RoomPreviewRules.IsGeneratedAttachmentText(body, reader.GetString(17)))
        {
            body = string.Empty;
        }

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
            ReplyToMessageId = replyToGuid is { } r ? new MessageId(r) : null,
            Body = recalledAt is not null ? null : body,
            MentionAll = reader.GetBoolean(10),
            CreatedAt = createdAt,
            EditedAt = editedAt,
            RecalledAt = recalledAt,
            PinnedAt = pinnedAt,
            ExpiresAt = expiresAt,
            // The id of a removed file stays: a device needs it to drop its stored copy.
            AttachmentObjectId = recalledAt is not null || attachmentGuid is not { } att ? null : new StorageObjectId(att),
            AttachmentFileName = noFile ? string.Empty : reader.GetString(17),
            AttachmentContentType = noFile ? string.Empty : reader.GetString(18),
            AttachmentSizeBytes = noFile ? 0L : reader.GetInt64(19),
            AttachmentWidth = noFile ? 0 : reader.GetInt32(20),
            AttachmentHeight = noFile ? 0 : reader.GetInt32(21),
            RemovedFile = fileRemoved ? RoomPreviewRules.KindOfRemoved(reader.GetString(18)) : RemovedFileKind.None,

            // Write-returning statements select 23 columns (the writer is never erased); read statements append sender_erased.
            SenderErased = reader.FieldCount > 23 && reader.GetBoolean(23),
        };
    }

    private static LastMessageAttachmentKind RemovedKindOf(string? contentType)
        => RoomPreviewRules.KindOfRemoved(contentType) == RemovedFileKind.Picture ? LastMessageAttachmentKind.RemovedPicture : LastMessageAttachmentKind.RemovedFile;

    public static async Task<RoomSummaryRecord> ReadRoomSummaryAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Guid? peerGuid = await reader.ReadNullableGuidAsync(4, ct).ConfigureAwait(false);
        Guid? avatarGuid = await reader.ReadNullableGuidAsync(12, ct).ConfigureAwait(false);
        DateTimeOffset? mutedUntil = await reader.ReadNullableDateTimeOffsetAsync(14, ct).ConfigureAwait(false);
        Guid? pinnedMsgGuid = await reader.ReadNullableGuidAsync(20, ct).ConfigureAwait(false);
        Guid? lastSenderGuid = await reader.ReadNullableGuidAsync(26, ct).ConfigureAwait(false);
        string? lastContentType = await reader.ReadNullableStringAsync(29, ct).ConfigureAwait(false);
        string? lastFileName = await reader.ReadNullableStringAsync(30, ct).ConfigureAwait(false);
        DateTimeOffset lastActivityAt = await reader.GetFieldValueAsync<DateTimeOffset>(32, ct).ConfigureAwait(false);
        DateTimeOffset? lastExpiresAt = await reader.ReadNullableDateTimeOffsetAsync(33, ct).ConfigureAwait(false);
        bool lastFileRemoved = reader.GetBoolean(35);
        string? pinnedRemovedFileName = await reader.ReadNullableStringAsync(36, ct).ConfigureAwait(false);
        string lastPreview = reader.GetString(28);
        if (lastFileRemoved && RoomPreviewRules.IsGeneratedAttachmentText(lastPreview, lastFileName))
        {
            lastPreview = string.Empty;
        }

        string pinnedPreview = reader.GetString(21);
        if (RoomPreviewRules.IsGeneratedAttachmentText(pinnedPreview, pinnedRemovedFileName))
        {
            pinnedPreview = string.Empty;
        }


        return new RoomSummaryRecord
        {
            RoomId = new RoomId(reader.GetGuid(0)),
            Kind = (RoomKind)reader.GetInt16(1),
            Name = reader.GetString(2),
            Topic = reader.GetString(3),
            PeerMemberId = peerGuid is { } peer ? new MemberId(peer) : null,
            LastSeq = reader.GetInt64(5),
            MemberCount = reader.GetInt32(6),
            MyRole = (RoomMemberRole)reader.GetInt16(7),
            LastReadSeq = reader.GetInt64(8),
            MentionCount = reader.GetInt32(9),
            UnreadCountCapped = reader.GetInt32(10),
            AllMentionCountCapped = reader.GetInt32(11),
            AvatarObjectId = avatarGuid is { } av ? new StorageObjectId(av) : null,
            IsPinned = reader.GetBoolean(13),
            MutedUntilUnixMs = ChatDomainPolicy.ToWireMutedUntilUnixMs(mutedUntil),
            IsHidden = reader.GetBoolean(15),
            MemberPermissions = (RoomMemberPermissions)reader.GetInt32(16),
            HighlightAdminMessages = reader.GetBoolean(17),
            AllowNewMemberHistory = reader.GetBoolean(18),
            DisappearingSeconds = reader.GetInt32(19),
            PinnedMessageId = pinnedMsgGuid is { } pm ? new MessageId(pm) : null,
            PinnedMessagePreview = pinnedPreview,
            ManagedUnitKind = OrganizationUnitRules.KindFromManagedSource(reader.GetString(22)),
            NotifyLevel = (NotifyLevel)reader.GetInt16(23),
            IsSharingBlocked = reader.GetBoolean(24),
            LastMessageSeq = reader.GetInt64(25),
            LastMessageSenderId = lastSenderGuid is { } sender ? new MemberId(sender) : null,
            IsLastMessageSenderErased = reader.GetBoolean(27),
            LastMessagePreview = lastPreview,
            LastMessageAttachment = lastFileRemoved ? RemovedKindOf(lastContentType)
                : lastContentType is null ? LastMessageAttachmentKind.None
                : RoomPreviewRules.KindOfAttachment(lastContentType, lastFileName),
            IsLastMessageRecalled = reader.GetBoolean(31),
            LastActivityAt = lastActivityAt,
            LastMessageExpiresAt = lastExpiresAt,
            IsClosed = reader.GetBoolean(34),
        };
    }

    public static PublicChannelRecord ReadPublicChannel(NpgsqlDataReader reader)
        => new(new RoomId(reader.GetGuid(0)), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetBoolean(4));

    public static async Task<RoomSummaryRecord> ReadMutualGroupSummaryAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Guid? avatarGuid = await reader.ReadNullableGuidAsync(9, ct).ConfigureAwait(false);
        DateTimeOffset? mutedUntil = await reader.ReadNullableDateTimeOffsetAsync(11, ct).ConfigureAwait(false);

        return new RoomSummaryRecord
        {
            RoomId = new RoomId(reader.GetGuid(0)),
            Kind = (RoomKind)reader.GetInt16(1),
            Name = reader.GetString(2),
            Topic = reader.GetString(3),
            LastSeq = reader.GetInt64(4),
            MemberCount = reader.GetInt32(5),
            MyRole = (RoomMemberRole)reader.GetInt16(6),
            LastReadSeq = reader.GetInt64(7),
            MentionCount = reader.GetInt32(8),
            AvatarObjectId = avatarGuid is { } av ? new StorageObjectId(av) : null,
            IsPinned = reader.GetBoolean(10),
            MutedUntilUnixMs = ChatDomainPolicy.ToWireMutedUntilUnixMs(mutedUntil),
            IsHidden = reader.GetBoolean(12),
            MemberPermissions = (RoomMemberPermissions)reader.GetInt32(13),
            HighlightAdminMessages = reader.GetBoolean(14),
            AllowNewMemberHistory = reader.GetBoolean(15),
            DisappearingSeconds = reader.GetInt32(16),
            NotifyLevel = (NotifyLevel)reader.GetInt16(17),
            IsSharingBlocked = reader.GetBoolean(18),
        };
    }

    public static async Task<RoomBoardItemRecord> ReadBoardItemAsync(
        NpgsqlDataReader reader,
        string? overrideAuthorName,
        CancellationToken ct)
    {
        bool hasAuthorColumn = overrideAuthorName is null;
        int offset = hasAuthorColumn ? 1 : 0;
        string authorName = overrideAuthorName ?? reader.GetString(4);
        DateTimeOffset? dueAt = await reader.ReadNullableDateTimeOffsetAsync(7 + offset, ct).ConfigureAwait(false);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(9 + offset, ct).ConfigureAwait(false);
        DateTimeOffset updatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(10 + offset, ct).ConfigureAwait(false);

        return new RoomBoardItemRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new BoardItemId(reader.GetGuid(1)),
            RoomId = new RoomId(reader.GetGuid(2)),
            AuthorId = new MemberId(reader.GetGuid(3)),
            AuthorName = authorName,
            Kind = (RoomBoardItemKind)reader.GetInt16(4 + offset),
            Title = reader.GetString(5 + offset),
            Content = reader.GetString(6 + offset),
            DueAt = dueAt,
            IsPinned = reader.GetBoolean(8 + offset),
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        };
    }
}
