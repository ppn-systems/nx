// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Conversations;

/// <summary>Omnichannel conversations: list, assignment, markers and read state.</summary>
internal sealed class ConversationSocketClient : IConversationSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ConversationSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<SyncConversationsOutcome> SyncConversationsAsync(int limit, CancellationToken ct = default)
        => _channel.RequestPooledAsync<SyncConversations, SyncConversationsReply, SyncConversationsOutcome>(
            req => req.Limit = limit,
            static reply => new SyncConversationsOutcome(reply.Status, CopyConversations(reply.Conversations)),
            ct);

    /// <inheritdoc />
    public Task<InboxListOutcome> ListInboxAsync(InboxListQuery query, InboxPageKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _channel.RequestPooledAsync<ListInboxConversations, ListInboxConversationsReply, InboxListOutcome>(
            req => PopulateListInbox(req, query, after),
            static reply => CopyInbox(reply),
            ct,
            RequestRetryMode.Idempotent);
    }

    /// <inheritdoc />
    public Task<InboxCountsOutcome> GetInboxCountsAsync(IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(channelAccountIds);
        return _channel.RequestPooledAsync<GetInboxCounts, GetInboxCountsReply, InboxCountsOutcome>(
            req => req.ChannelAccountIds = [.. channelAccountIds],
            static reply => CopyInboxCounts(reply),
            ct,
            RequestRetryMode.Idempotent);
    }

    // The request is pooled: every field is written, so nothing of an earlier one stays.
    internal static void PopulateListInbox(ListInboxConversations req, InboxListQuery query, InboxPageKey? after)
    {
        req.NotAnswered = query.NotAnswered;
        req.Unread = query.Unread;
        req.Phone = query.Phone;
        req.AssigneeMemberId = query.AssigneeMemberId;
        req.Unassigned = query.Unassigned;
        req.TagIds = [.. query.TagIds];
        req.ChannelAccountIds = [.. query.ChannelAccountIds];
        req.LastMessageFromUnixMs = query.LastMessageFromUnixMs;
        req.LastMessageToUnixMs = query.LastMessageToUnixMs;
        req.StageId = query.StageId;
        req.AfterConversationId = after?.ConversationId ?? Guid.Empty;
        req.AfterPosition = after?.Position ?? 0;
        req.Limit = query.Limit;
    }

    internal static InboxListOutcome CopyInbox(ListInboxConversationsReply reply)
        => new(
            reply.Status,
            CopyConversations(reply.Conversations),
            reply.NextConversationId == Guid.Empty ? null : new InboxPageKey(reply.NextConversationId, reply.NextPosition));

    internal static InboxCountsOutcome CopyInboxCounts(GetInboxCountsReply reply)
        => new(reply.Status, reply.NotAnswered, reply.Unread, reply.Unassigned);

    /// <inheritdoc />
    public Task<GetConversationOutcome> GetConversationAsync(Guid conversationId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetConversation, GetConversationReply, GetConversationOutcome>(
            req => req.ConversationId = conversationId,
            static reply => CopyOutcome(reply),
            ct);

    internal static GetConversationOutcome CopyOutcome(GetConversationReply reply)
        => new(reply.Status, reply.Status == OpStatus.Ok ? CopyConversation(reply.Conversation) : null);

    /// <inheritdoc />
    public Task<OpStatus> SetConversationAssigneesAsync(
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);
        Guid[] ids = new Guid[assigneeMemberIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = assigneeMemberIds[i];
        }

        return _channel.SendMutationAsync<SetConversationAssignees>(
            req =>
            {
                req.ConversationId = conversationId;
                req.AssigneeMemberIds = ids;
            },
            ct);
    }

    /// <inheritdoc />
    public async Task<OpStatus> MarkConversationReadAsync(
        Guid conversationId,
        long upToSeq,
        CancellationToken ct = default)
    {
        try
        {
            return await _channel.RequestPooledAsync<MarkConversationRead, MutationResult, OpStatus>(
                    req =>
                    {
                        req.ConversationId = conversationId;
                        req.UpToSeq = upToSeq;
                    },
                    static reply => reply.Status,
                    ct,
                    RequestRetryMode.Idempotent)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus refused))
        {
            // A refusal is an answer: "mark all read" must not take it for a silent server.
            return refused;
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> SetConversationMarkerAsync(Guid conversationId, ConversationMarkerKind kind, bool enabled, long muteUntilUnixMs, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetConversationMarker>(req => PopulateSetConversationMarker(req, conversationId, kind, enabled, muteUntilUnixMs), ct);

    internal static void PopulateSetConversationMarker(SetConversationMarker req, Guid conversationId, ConversationMarkerKind kind, bool enabled, long muteUntilUnixMs)
    {
        req.ConversationId = conversationId;
        req.Kind = kind;
        req.Enabled = enabled;
        req.MuteUntilUnixMs = muteUntilUnixMs;
    }

    /// <inheritdoc />
    public IDisposable SubscribeConversationChanges(Action<ConversationSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ConversationChangedEvent>(pkt => callback(CopyConversation(pkt.Conversation)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeConversationRemovals(Action<Guid> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ConversationRemovedEvent>(pkt => callback(pkt.ConversationId));
    }

    /// <inheritdoc />
    public IDisposable SubscribeConversationMarkerChanges(Action<ConversationMarkerSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ConversationMarkerChangedEvent>(pkt => callback(CopyConversationMarker(pkt)));
    }

    internal static ConversationMarkerSnapshot CopyConversationMarker(ConversationMarkerChangedEvent pkt)
        => new(pkt.ConversationId, pkt.Pinned, pkt.MutedUntilUnixMs, pkt.ManualUnread);

    private static ConversationSnapshot[] CopyConversations(ConversationWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        ConversationSnapshot[] result = new ConversationSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyConversation(wire[i]);
        }

        return result;
    }

    internal static ConversationSnapshot CopyConversation(ConversationWire w)
        => new(
            w.ConversationId,
            w.ChannelAccountId,
            w.Channel,
            w.ContactId,
            w.ContactDisplayName ?? string.Empty,
            w.ContactAvatarObjectId,
            w.LastSeq,
            w.LastReadSeq,
            w.UnreadCount,
            w.LastMessageAtUnixMs,
            w.LastMessagePreview ?? string.Empty,
            [.. w.AssigneeMemberIds ?? []],
            [.. w.TagIds ?? []],
            w.Kind,
            Math.Max(0, w.GroupMemberCount),
            w.Pinned,
            w.MutedUntilUnixMs,
            w.ManualUnread,
            w.ReplyDeadlineAtUnixMs,
            w.LastModSeq,
            w.OpenDealStageId,
            w.FollowUpDueAtUnixMs,
            w.IsStranger);
}
