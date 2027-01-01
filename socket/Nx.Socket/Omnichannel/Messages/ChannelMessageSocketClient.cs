// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Contracts.Omnichannel.Polls.C2S;
using Nx.Contracts.Omnichannel.Polls.S2C;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;

namespace Nx.Socket.Omnichannel.Messages;

/// <summary>Omnichannel conversation messages and notes.</summary>
internal sealed class ChannelMessageSocketClient : IChannelMessageSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ChannelMessageSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<ConversationHistoryOutcome> LoadOlderConversationHistoryAsync(Guid conversationId, long beforeSeq, int limit, CancellationToken ct = default)
        => _channel.RequestPooledAsync<LoadOlderConversationHistory, LoadOlderConversationHistoryReply, ConversationHistoryOutcome>(
            req => PopulateLoadOlderConversationHistory(req, conversationId, beforeSeq, limit),
            static reply => CopyConversationHistory(reply),
            ct);

    /// <inheritdoc />
    public IDisposable SubscribeConversationHistoryFetchFinished(Action<ConversationHistoryFetchFinishedSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ConversationHistoryFetchFinishedEvent>(pkt => callback(CopyConversationHistoryFetchFinished(pkt)));
    }

    internal static void PopulateLoadOlderConversationHistory(LoadOlderConversationHistory req, Guid conversationId, long beforeSeq, int limit)
    {
        req.ConversationId = conversationId;
        req.BeforeSeq = beforeSeq;
        req.Limit = limit;
    }

    internal static ConversationHistoryOutcome CopyConversationHistory(LoadOlderConversationHistoryReply reply)
        => new(reply.Status, reply.State, reply.CommandId, CopyChannelMessages(reply.Messages));

    internal static ConversationHistoryFetchFinishedSnapshot CopyConversationHistoryFetchFinished(ConversationHistoryFetchFinishedEvent pkt)
        => new(pkt.CommandId, pkt.Outcome);

    /// <inheritdoc />
    public Task<SyncConversationOutcome> SyncConversationAsync(
        Guid conversationId,
        long afterModSeq,
        int limit,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<SyncConversation, SyncConversationReply, SyncConversationOutcome>(
            req =>
            {
                req.ConversationId = conversationId;
                req.AfterModSeq = afterModSeq;
                req.Limit = limit;
            },
            static reply => new SyncConversationOutcome(
                reply.Status,
                reply.HasMore,
                reply.Cursor,
                CopyChannelMessages(reply.Messages)),
            ct);

    /// <inheritdoc />
    public Task<SendChannelMessageOutcome> SendChannelMessageAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        Guid? attachmentObjectId,
        IReadOnlyList<ChannelMentionWire> mentions,
        Guid? quotedMessageId,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<SendChannelMessage, SendChannelMessageReply, SendChannelMessageOutcome>(
            req => PopulateSendChannelMessage(req, conversationId, clientMessageId, body, attachmentObjectId, mentions, quotedMessageId),
            static reply => CopySendOutcome(reply),
            ct);

    /// <inheritdoc />
    public Task<SendChannelMessageOutcome> AddInternalNoteAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<AddInternalNote, SendChannelMessageReply, SendChannelMessageOutcome>(
            req =>
            {
                req.ConversationId = conversationId;
                req.ClientMessageId = clientMessageId;
                req.Body = body ?? string.Empty;
            },
            static reply => CopySendOutcome(reply),
            ct);

    internal static SendChannelMessageOutcome CopySendOutcome(SendChannelMessageReply reply)
        => new(reply.Status, reply.MessageId, reply.Seq, reply.CreatedAtUnixMs, reply.ReplyWindowClosed);

    /// <inheritdoc />
    public Task<OpStatus> ReactMessageAsync(Guid conversationId, Guid messageId, Reaction reaction, CancellationToken ct = default)
        => _channel.SendMutationAsync<ReactMessage>(req => PopulateReactMessage(req, conversationId, messageId, reaction), ct);

    /// <inheritdoc />
    public Task<OpStatus> RecallChannelMessageAsync(Guid conversationId, Guid messageId, CancellationToken ct = default)
        => _channel.SendMutationAsync<RecallChannelMessage>(req => PopulateRecallChannelMessage(req, conversationId, messageId), ct);

    internal static void PopulateSendChannelMessage(SendChannelMessage req, Guid conversationId, Guid clientMessageId, string? body, Guid? attachmentObjectId, IReadOnlyList<ChannelMentionWire> mentions, Guid? quotedMessageId)
    {
        ArgumentNullException.ThrowIfNull(mentions);
        req.ConversationId = conversationId;
        req.ClientMessageId = clientMessageId;
        req.Body = body ?? string.Empty;
        req.AttachmentObjectId = attachmentObjectId ?? Guid.Empty;
        req.QuotedMessageId = quotedMessageId ?? Guid.Empty;
        req.Mentions = mentions.Count == 0 ? [] : [.. mentions];
    }

    internal static void PopulateReactMessage(ReactMessage req, Guid conversationId, Guid messageId, Reaction reaction)
    {
        req.ConversationId = conversationId;
        req.MessageId = messageId;
        req.Reaction = reaction;
    }

    internal static void PopulateRecallChannelMessage(RecallChannelMessage req, Guid conversationId, Guid messageId)
    {
        req.ConversationId = conversationId;
        req.MessageId = messageId;
    }

    /// <inheritdoc />
    public IDisposable SubscribeChannelMessages(Action<ChannelMessageSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ChannelMessageEvent>(pkt => callback(CopyChannelMessage(pkt.Message)));
    }

    private static ChannelMessageSnapshot[] CopyChannelMessages(ChannelMessageWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        ChannelMessageSnapshot[] result = new ChannelMessageSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyChannelMessage(wire[i]);
        }

        return result;
    }

    private static ChannelMessageSnapshot CopyChannelMessage(ChannelMessageWire w)
        => new(
            w.MessageId,
            w.ConversationId,
            w.Seq,
            w.Direction,
            w.SenderMemberId,
            w.ClientMessageId,
            w.Body ?? string.Empty,
            w.AttachmentObjectId,
            w.AttachmentFileName ?? string.Empty,
            w.AttachmentContentType ?? string.Empty,
            w.AttachmentSizeBytes,
            w.DeliveryState,
            w.CreatedAtUnixMs,
            w.QuotedMessageId,
            w.IsRecalled,
            w.CustomerReaction,
            w.AgentReaction,
            w.SenderProviderUserId ?? string.Empty,
            w.SenderDisplayName ?? string.Empty,
            w.ModSeq,
            w.FailureReason,
            CopyChannelPoll(w.Poll),
            ChannelFriendSocketClient.CopyChannelFriendInvite(w.FriendInvite),
            w.RemovedFile);

    internal static ChannelPollSnapshot? CopyChannelPoll(ChannelPollWire? w)
    {
        if (w is null || !w.HasPoll)
        {
            return null;
        }

        string[] texts = w.Options ?? [];
        int[] counts = w.Counts ?? [];
        bool[] chosen = w.Chosen ?? [];
        ChannelPollOptionSnapshot[] options = new ChannelPollOptionSnapshot[Math.Min(texts.Length, Math.Min(counts.Length, chosen.Length))];
        for (int i = 0; i < options.Length; i++)
        {
            options[i] = new ChannelPollOptionSnapshot(texts[i] ?? string.Empty, counts[i], chosen[i]);
        }

        return new ChannelPollSnapshot(
            options,
            w.OptionsCut,
            w.Multiple,
            w.Anonymous,
            w.ResultHidden,
            w.IsOwn,
            w.IsClosed,
            w.IsOutdated,
            w.ClosesAtUnixMs,
            w.RefreshedAtUnixMs,
            w.Version,
            w.CreatedByMemberId,
            w.LastVoteMemberId,
            w.LastVoteAtUnixMs);
    }

    public Task<VoteChannelPollOutcome> VoteChannelPollAsync(Guid clientRequestId, Guid conversationId, Guid messageId, int version, IReadOnlyList<int> positions, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(positions);
        return _channel.RequestPooledAsync<VoteChannelPoll, VoteChannelPollReply, VoteChannelPollOutcome>(
            req =>
            {
                req.ClientRequestId = clientRequestId;
                req.ConversationId = conversationId;
                req.MessageId = messageId;
                req.Version = version;
                req.Positions = [.. positions];
            },
            static reply => new VoteChannelPollOutcome(reply.Status, CopyChannelPoll(reply.Poll)),
            ct);
    }

    public Task<OpStatus> CreateChannelPollAsync(Guid clientRequestId, Guid conversationId, string question, IReadOnlyList<string> options, bool multiple, bool anonymous, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(options);
        return _channel.RequestPooledAsync<CreateChannelPoll, CreateChannelPollReply, OpStatus>(
            req =>
            {
                req.ClientRequestId = clientRequestId;
                req.ConversationId = conversationId;
                req.Question = question;
                req.Options = [.. options];
                req.Multiple = multiple;
                req.Anonymous = anonymous;
            },
            static reply => reply.Status,
            ct);
    }

    public Task<OpStatus> EndChannelPollAsync(Guid clientRequestId, Guid conversationId, Guid messageId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<EndChannelPoll, EndChannelPollReply, OpStatus>(
            req =>
            {
                req.ClientRequestId = clientRequestId;
                req.ConversationId = conversationId;
                req.MessageId = messageId;
            },
            static reply => reply.Status,
            ct);

    public Task<ChannelPollActionOutcome> GetChannelPollActionAsync(Guid clientRequestId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetChannelPollAction, GetChannelPollActionReply, ChannelPollActionOutcome>(
            req => req.ClientRequestId = clientRequestId,
            static reply => new ChannelPollActionOutcome(reply.Status, reply.ActionStatus),
            ct);

    public IDisposable SubscribeChannelPollActionFinished(Action<ChannelPollActionFinishedSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ChannelPollActionFinishedEvent>(pkt => callback(new ChannelPollActionFinishedSnapshot(pkt.ClientRequestId, pkt.Outcome)));
    }

    public Task<RefreshChannelPollOutcome> RefreshChannelPollAsync(Guid conversationId, Guid messageId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<RefreshChannelPoll, RefreshChannelPollReply, RefreshChannelPollOutcome>(
            req => PopulateRefreshChannelPoll(req, conversationId, messageId),
            static reply => CopyRefreshChannelPoll(reply),
            ct);

    internal static void PopulateRefreshChannelPoll(RefreshChannelPoll req, Guid conversationId, Guid messageId)
    {
        req.ConversationId = conversationId;
        req.MessageId = messageId;
    }

    internal static RefreshChannelPollOutcome CopyRefreshChannelPoll(RefreshChannelPollReply reply)
        => new(reply.Status, reply.CommandId, CopyChannelPoll(reply.Poll));

    public IDisposable SubscribeChannelPollChanged(Action<ChannelPollChangedSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ChannelPollChangedEvent>(pkt =>
        {
            if (CopyChannelPoll(pkt.Poll) is { } poll)
            {
                callback(new ChannelPollChangedSnapshot(pkt.ConversationId, pkt.MessageId, poll));
            }
        });
    }

    public IDisposable SubscribeChannelPollReadFinished(Action<ChannelPollReadFinishedSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ChannelPollReadFinishedEvent>(pkt => callback(new ChannelPollReadFinishedSnapshot(pkt.CommandId, pkt.Outcome)));
    }
}
