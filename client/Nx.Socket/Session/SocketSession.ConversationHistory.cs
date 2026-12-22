// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <inheritdoc />
    public Task<ConversationHistoryOutcome> LoadOlderConversationHistoryAsync(Guid conversationId, long beforeSeq, int limit, CancellationToken ct = default)
        => this.RequestPooledAsync<LoadOlderConversationHistory, LoadOlderConversationHistoryReply, ConversationHistoryOutcome>(
            req => PopulateLoadOlderConversationHistory(req, conversationId, beforeSeq, limit),
            static reply => CopyConversationHistory(reply),
            ct);

    /// <inheritdoc />
    public IDisposable SubscribeConversationHistoryFetchFinished(Action<ConversationHistoryFetchFinishedSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<ConversationHistoryFetchFinishedEvent>(pkt => callback(CopyConversationHistoryFetchFinished(pkt)));
    }

    internal static void PopulateLoadOlderConversationHistory(LoadOlderConversationHistory req, Guid conversationId, long beforeSeq, int limit)
    {
        req.ConversationId = conversationId;
        req.BeforeSeq = beforeSeq;
        req.Limit = limit;
    }

    internal static ConversationHistoryOutcome CopyConversationHistory(LoadOlderConversationHistoryReply reply)
        => new(reply.Status, reply.ConversationId, reply.State, reply.CommandId, CopyChannelMessages(reply.Messages));

    internal static ConversationHistoryFetchFinishedSnapshot CopyConversationHistoryFetchFinished(ConversationHistoryFetchFinishedEvent pkt)
        => new(pkt.CommandId, pkt.Outcome);
}
