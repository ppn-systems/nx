// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Nx.Contracts.Omnichannel.FriendRequests.S2C;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Contacts;

/// <summary>Channel friend requests and find-by-phone.</summary>
internal sealed class ChannelFriendSocketClient : IChannelFriendSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ChannelFriendSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<ChannelFriendRequestStartOutcome> FindChannelFriendByPhoneAsync(Guid channelAccountId, string phone, CancellationToken ct = default)
        => _channel.RequestPooledAsync<FindChannelFriendByPhone, ChannelFriendRequestStartedReply, ChannelFriendRequestStartOutcome>(
            req => PopulateFindChannelFriendByPhone(req, channelAccountId, phone),
            static reply => CopyChannelFriendStarted(reply),
            ct);

    /// <inheritdoc />
    public Task<ChannelFriendRequestStartOutcome> SendChannelFriendRequestAsync(Guid channelAccountId, Guid lookupRequestId, string greeting, CancellationToken ct = default)
        => _channel.RequestPooledAsync<SendChannelFriendRequest, ChannelFriendRequestStartedReply, ChannelFriendRequestStartOutcome>(
            req => PopulateSendChannelFriendRequest(req, channelAccountId, lookupRequestId, greeting),
            static reply => CopyChannelFriendStarted(reply),
            ct);

    /// <inheritdoc />
    public Task<ChannelFriendRequestStartOutcome> UndoChannelFriendRequestAsync(Guid channelAccountId, Guid sendRequestId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<UndoChannelFriendRequest, ChannelFriendRequestStartedReply, ChannelFriendRequestStartOutcome>(
            req => PopulateUndoChannelFriendRequest(req, channelAccountId, sendRequestId),
            static reply => CopyChannelFriendStarted(reply),
            ct);

    /// <inheritdoc />
    public Task<AnswerChannelFriendInviteOutcome> AnswerChannelFriendInviteAsync(Guid conversationId, Guid messageId, ChannelFriendInviteAnswer answer, CancellationToken ct = default)
        => _channel.RequestPooledAsync<AnswerChannelFriendInvite, AnswerChannelFriendInviteReply, AnswerChannelFriendInviteOutcome>(
            req => PopulateAnswerChannelFriendInvite(req, conversationId, messageId, answer),
            static reply => CopyAnswerChannelFriendInvite(reply),
            ct);

    /// <inheritdoc />
    public IDisposable SubscribeChannelFriendInviteChanged(Action<ChannelFriendInviteChangedSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ChannelFriendInviteChangedEvent>(pkt =>
        {
            if (CopyChannelFriendInvite(pkt.Invite) is { } invite)
            {
                callback(new ChannelFriendInviteChangedSnapshot(pkt.ConversationId, pkt.MessageId, invite));
            }
        });
    }

    internal static void PopulateAnswerChannelFriendInvite(AnswerChannelFriendInvite req, Guid conversationId, Guid messageId, ChannelFriendInviteAnswer answer)
    {
        req.ConversationId = conversationId;
        req.MessageId = messageId;
        req.Answer = answer;
    }

    internal static AnswerChannelFriendInviteOutcome CopyAnswerChannelFriendInvite(AnswerChannelFriendInviteReply reply)
        => new(reply.Status, reply.Refusal, CopyChannelFriendInvite(reply.Invite));

    internal static ChannelFriendInviteSnapshot? CopyChannelFriendInvite(ChannelFriendInviteWire? w)
        => w is null || !w.HasInvite ? null : new ChannelFriendInviteSnapshot(w.State, w.Note, w.RequestedAtUnixMs, w.ClosedAtUnixMs);

    /// <inheritdoc />
    public Task<ChannelFriendRequestPollOutcome> GetChannelFriendRequestAsync(Guid requestId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetChannelFriendRequest, GetChannelFriendRequestReply, ChannelFriendRequestPollOutcome>(
            req => PopulateGetChannelFriendRequest(req, requestId),
            static reply => CopyChannelFriendPoll(reply),
            ct);

    internal static void PopulateFindChannelFriendByPhone(FindChannelFriendByPhone req, Guid channelAccountId, string phone)
    {
        req.ChannelAccountId = channelAccountId;
        req.Phone = phone ?? string.Empty;
    }

    internal static void PopulateSendChannelFriendRequest(SendChannelFriendRequest req, Guid channelAccountId, Guid lookupRequestId, string greeting)
    {
        req.ChannelAccountId = channelAccountId;
        req.LookupRequestId = lookupRequestId;
        req.Greeting = greeting ?? string.Empty;
    }

    internal static void PopulateUndoChannelFriendRequest(UndoChannelFriendRequest req, Guid channelAccountId, Guid sendRequestId)
    {
        req.ChannelAccountId = channelAccountId;
        req.SendRequestId = sendRequestId;
    }

    internal static void PopulateGetChannelFriendRequest(GetChannelFriendRequest req, Guid requestId)
        => req.RequestId = requestId;

    internal static ChannelFriendRequestStartOutcome CopyChannelFriendStarted(ChannelFriendRequestStartedReply reply)
        => new(reply.Status, reply.Refusal, reply.RequestId);

    internal static ChannelFriendRequestPollOutcome CopyChannelFriendPoll(GetChannelFriendRequestReply reply)
        => new(reply.Status, reply.RequestStatus, reply.DisplayName ?? string.Empty, reply.ErrorCode ?? string.Empty);
}
