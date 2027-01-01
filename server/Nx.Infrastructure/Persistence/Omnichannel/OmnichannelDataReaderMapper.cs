// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Maps <see cref="NpgsqlDataReader"/> rows into records of the sub-namespaces of <c>Nx.Domain.Omnichannel</c>.
/// Column order matches the column constants of the <c>*Sql</c> class whose statement it reads.
/// </summary>
internal static class OmnichannelDataReaderMapper
{
    public static async Task<ChannelAccountRecord> ReadAccountAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        return new ChannelAccountRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = reader.GetGuid(1),
            Kind = (ChannelKind)(byte)reader.GetInt16(2),
            DisplayName = reader.GetString(3),
            ExternalAccountUid = await reader.ReadNullableStringAsync(4, ct).ConfigureAwait(false),
            State = (ChannelAccountState)(byte)reader.GetInt16(5),
            StateReason = reader.GetString(6),
            EgressProxyId = await reader.ReadNullableGuidAsync(7, ct).ConfigureAwait(false),
            CreatedByMemberId = new MemberId(reader.GetGuid(8)),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
            UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
            LastConnectedAt = await reader.ReadNullableDateTimeOffsetAsync(11, ct).ConfigureAwait(false),
            ManagerMemberId = await reader.ReadNullableGuidAsync(12, ct).ConfigureAwait(false) is { } manager ? new MemberId(manager) : null,
            DownSince = await reader.ReadNullableDateTimeOffsetAsync(13, ct).ConfigureAwait(false),
            UnservedSince = await reader.ReadNullableDateTimeOffsetAsync(14, ct).ConfigureAwait(false),
        };
    }

    public static async Task<ConversationRecord> ReadConversationAsync(NpgsqlDataReader reader, CancellationToken ct)
        => await ReadConversationAsync(reader, 12, 14, 16, ct).ConfigureAwait(false);

    public static async Task<ConversationRecord> ReadConversationAsync(NpgsqlDataReader reader, int routingOrdinal, int kindOrdinal, int changeOrdinal, CancellationToken ct)
    {
        return new ConversationRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = reader.GetGuid(1),
            ChannelAccountId = reader.GetGuid(2),
            ContactId = reader.GetGuid(3),
            ProviderThreadId = reader.GetString(4),
            State = (ConversationState)(byte)reader.GetInt16(5),
            LastSeq = reader.GetInt64(6),
            LastMessageAt = await reader.ReadNullableDateTimeOffsetAsync(7, ct).ConfigureAwait(false),
            LastInboundAt = await reader.ReadNullableDateTimeOffsetAsync(8, ct).ConfigureAwait(false),
            AssigneeMemberIds = await reader.GetFieldValueAsync<Guid[]>(9, ct).ConfigureAwait(false),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
            UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false),
            WaitingSince = await reader.ReadNullableDateTimeOffsetAsync(routingOrdinal, ct).ConfigureAwait(false),
            PreviousAssigneeMemberIds = await reader.GetFieldValueAsync<Guid[]>(routingOrdinal + 1, ct).ConfigureAwait(false),
            Kind = (ChannelConversationKind)(byte)reader.GetInt16(kindOrdinal),
            GroupMemberCount = reader.GetInt32(kindOrdinal + 1),
            LastModSeq = reader.GetInt64(changeOrdinal),
        };
    }

    public static async Task<ConversationSummary> ReadSummaryAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        ConversationRecord conversation = await ReadConversationAsync(reader, 17, 20, 26, ct).ConfigureAwait(false);
        return new ConversationSummary
        {
            Conversation = conversation,
            ContactDisplayName = reader.GetString(12),
            ContactAvatarObjectId = await reader.ReadNullableGuidAsync(13, ct).ConfigureAwait(false),
            LastReadSeq = reader.GetInt64(14),
            UnreadCount = reader.GetInt32(15),
            LastMessagePreview = reader.GetString(16),
            TagIds = await reader.GetFieldValueAsync<Guid[]>(19, ct).ConfigureAwait(false),
            Marker = new ConversationMarkerState
            {
                Pinned = reader.GetBoolean(22),
                MutedUntil = await reader.ReadNullableDateTimeOffsetAsync(23, ct).ConfigureAwait(false),
                ManualUnread = reader.GetBoolean(24),
            },
            ChannelKind = (ChannelKind)(byte)reader.GetInt16(25),
            OpenDealStageId = await reader.ReadNullableGuidAsync(27, ct).ConfigureAwait(false),
            FollowUpDueAt = await reader.ReadNullableDateTimeOffsetAsync(28, ct).ConfigureAwait(false),
            IsStranger = reader.GetBoolean(29),
        };
    }

    public static async Task<ChannelMessageRecord> ReadMessageAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        // A removed file keeps its object id only, and says its kind unless the message is recalled.
        bool removed = !await reader.IsDBNullAsync(47, ct).ConfigureAwait(false);
        DateTimeOffset? recalledAt = await reader.ReadNullableDateTimeOffsetAsync(17, ct).ConfigureAwait(false);
        return new ChannelMessageRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            ConversationId = reader.GetGuid(1),
            Seq = reader.GetInt64(2),
            Id = reader.GetGuid(3),
            Direction = (MessageDirection)(byte)reader.GetInt16(4),
            ProviderMessageId = await reader.ReadNullableStringAsync(5, ct).ConfigureAwait(false),
            ClientMessageId = await reader.ReadNullableGuidAsync(6, ct).ConfigureAwait(false),
            SenderMemberId = await reader.ReadNullableGuidAsync(7, ct).ConfigureAwait(false),
            Body = reader.GetString(8),
            AttachmentObjectId = await reader.ReadNullableGuidAsync(9, ct).ConfigureAwait(false),
            AttachmentFileName = removed ? string.Empty : reader.GetString(10),
            AttachmentContentType = removed ? string.Empty : reader.GetString(11),
            AttachmentSizeBytes = removed ? 0L : reader.GetInt64(12),
            RemovedFile = removed && recalledAt is null ? RoomPreviewRules.KindOfRemoved(reader.GetString(11)) : RemovedFileKind.None,
            DeliveryState = (DeliveryState)(byte)reader.GetInt16(13),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(14, ct).ConfigureAwait(false),
            ProviderCliMessageId = await reader.ReadNullableStringAsync(15, ct).ConfigureAwait(false),
            QuotedMessageId = await reader.ReadNullableGuidAsync(16, ct).ConfigureAwait(false),
            RecalledAt = recalledAt,
            CustomerReaction = (Reaction)(byte)reader.GetInt16(18),
            AgentReaction = (Reaction)(byte)reader.GetInt16(19),
            SenderProviderUserId = await reader.ReadNullableStringAsync(20, ct).ConfigureAwait(false) ?? string.Empty,
            SenderDisplayName = await reader.ReadNullableStringAsync(21, ct).ConfigureAwait(false) ?? string.Empty,
            ModSeq = reader.GetInt64(22),
            FailureReason = (DeliveryFailureReason)(byte)reader.GetInt16(23),
            Poll = await ReadPollAsync(reader, 24, ct).ConfigureAwait(false),
            FriendInvite = await ReadFriendInviteAsync(reader, 42, ct).ConfigureAwait(false),
        };
    }

    // The columns of ChannelMessageSql's invite join; all of them are NULL for a message that is no friend request.
    private static async Task<ChannelFriendInviteRecord?> ReadFriendInviteAsync(NpgsqlDataReader reader, int first, CancellationToken ct)
        => await reader.IsDBNullAsync(first, ct).ConfigureAwait(false)
            ? null
            : new ChannelFriendInviteRecord(
                (ChannelFriendInviteState)(byte)reader.GetInt16(first),
                (ChannelFriendInviteNote)(byte)reader.GetInt16(first + 1),
                await reader.GetFieldValueAsync<DateTimeOffset>(first + 2, ct).ConfigureAwait(false),
                await reader.ReadNullableDateTimeOffsetAsync(first + 3, ct).ConfigureAwait(false),
                await reader.ReadNullableGuidAsync(first + 4, ct).ConfigureAwait(false));

    // The columns of ChannelMessageSql's poll join; all of them are NULL for a message that is no poll.
    private static async Task<ChannelPollRecord?> ReadPollAsync(NpgsqlDataReader reader, int first, CancellationToken ct)
    {
        if (await reader.IsDBNullAsync(first, ct).ConfigureAwait(false))
        {
            return null;
        }

        return new ChannelPollRecord
        {
            ProviderPollId = reader.GetInt64(first),
            OptionTexts = await reader.GetFieldValueAsync<string[]>(first + 1, ct).ConfigureAwait(false),
            OptionCounts = await reader.GetFieldValueAsync<int[]>(first + 2, ct).ConfigureAwait(false),
            OptionChosen = await reader.GetFieldValueAsync<bool[]>(first + 3, ct).ConfigureAwait(false),
            OptionsCut = reader.GetBoolean(first + 4),
            IsMultiple = reader.GetBoolean(first + 5),
            IsAnonymous = reader.GetBoolean(first + 6),
            IsResultHidden = reader.GetBoolean(first + 7),
            IsOwn = reader.GetBoolean(first + 8),
            IsClosed = reader.GetBoolean(first + 9),
            IsOutdated = reader.GetBoolean(first + 10),
            ClosesAt = await reader.ReadNullableDateTimeOffsetAsync(first + 11, ct).ConfigureAwait(false),
            RefreshedAt = await reader.ReadNullableDateTimeOffsetAsync(first + 12, ct).ConfigureAwait(false),
            Version = reader.GetInt32(first + 13),
            OptionIds = await reader.GetFieldValueAsync<long[]>(first + 14, ct).ConfigureAwait(false),
            CreatedByMemberId = await reader.ReadNullableGuidAsync(first + 15, ct).ConfigureAwait(false),
            LastVoteMemberId = await reader.ReadNullableGuidAsync(first + 16, ct).ConfigureAwait(false),
            LastVoteAt = await reader.ReadNullableDateTimeOffsetAsync(first + 17, ct).ConfigureAwait(false),
        };
    }

    public static Task<InboundEventRecord> ReadInboundEventAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        // Ordinal 5 (received_at) is selected for the claim ordering but no longer mapped.
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new InboundEventRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = reader.GetGuid(1),
            ChannelAccountId = reader.GetGuid(2),
            ProviderEventKey = reader.GetString(3),
            PayloadJson = reader.GetString(4),
            Attempts = reader.GetInt16(6),
            ChannelKind = (ChannelKind)(byte)reader.GetInt16(7),
            AccountState = (ChannelAccountState)(byte)reader.GetInt16(8),
        });
    }

    public static async Task<OutboundJobRecord> ReadOutboundJobAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        return new OutboundJobRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = reader.GetGuid(1),
            ChannelAccountId = reader.GetGuid(2),
            ConversationId = reader.GetGuid(3),
            MessageId = reader.GetGuid(4),
            State = (OutboundJobState)reader.GetInt16(5),
            Attempts = reader.GetInt16(6),
            DueAt = await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false),
            ProviderMessageId = await reader.ReadNullableStringAsync(8, ct).ConfigureAwait(false),
            Kind = (OutboundJobKind)reader.GetInt16(9),
            Reaction = (Reaction)(byte)reader.GetInt16(10),
        };
    }

    public static async Task<ConnectorCommandRecord> ReadCommandAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        return new ConnectorCommandRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = reader.GetGuid(1),
            ChannelKind = (ChannelKind)(byte)reader.GetInt16(2),
            ChannelAccountId = await reader.ReadNullableGuidAsync(3, ct).ConfigureAwait(false),
            Kind = (ConnectorCommandKind)reader.GetInt16(4),
            State = (ConnectorCommandState)reader.GetInt16(5),
            RequestedByMemberId = new MemberId(reader.GetGuid(6)),
            PayloadJson = reader.GetString(7),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(8, ct).ConfigureAwait(false),
            UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
            ExpiresAt = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
        };
    }
}
