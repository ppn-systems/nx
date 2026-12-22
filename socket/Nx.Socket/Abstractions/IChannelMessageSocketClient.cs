// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Abstractions;

/// <summary>Omnichannel conversation messages and notes.</summary>
public interface IChannelMessageSocketClient
{
    /// <summary>Loads stored messages older than <paramref name="beforeSeq"/> (which may be negative) or, when none are stored, asks the provider for older history.</summary>
    Task<ConversationHistoryOutcome> LoadOlderConversationHistoryAsync(Guid conversationId, long beforeSeq, int limit, CancellationToken ct = default);

    /// <summary>Subscribes to the push that reports a provider history fetch requested by the caller finished.</summary>
    IDisposable SubscribeConversationHistoryFetchFinished(Action<ConversationHistoryFetchFinishedSnapshot> callback);

    /// <summary>Fetches messages of one conversation with a sequence greater than <paramref name="afterSeq"/>.</summary>
    Task<SyncConversationOutcome> SyncConversationAsync(
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Sends an outbound reply to the customer.</summary>
    Task<SendChannelMessageOutcome> SendChannelMessageAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        Guid? attachmentObjectId,
        IReadOnlyList<ChannelMentionWire> mentions,
        CancellationToken ct = default);

    /// <summary>Adds an internal note visible to agents only.</summary>
    Task<SendChannelMessageOutcome> AddInternalNoteAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default);

    /// <summary>Sets the caller's reaction on a message of a conversation; <see cref="Reaction.None"/> is refused by the server.</summary>
    Task<OpStatus> ReactMessageAsync(Guid conversationId, Guid messageId, Reaction reaction, CancellationToken ct = default);

    /// <summary>Recalls an agent-sent Zalo message for both sides; the recalled row arrives through the channel message push.</summary>
    Task<OpStatus> RecallChannelMessageAsync(Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Subscribes to live omnichannel message pushes.</summary>
    IDisposable SubscribeChannelMessages(Action<ChannelMessageSnapshot> callback);
}
