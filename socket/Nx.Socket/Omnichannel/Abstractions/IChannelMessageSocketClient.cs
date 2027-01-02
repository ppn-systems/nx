// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Omnichannel conversation messages and notes.</summary>
public interface IChannelMessageSocketClient
{
    /// <summary>Loads stored messages older than <paramref name="beforeSeq"/> (which may be negative) or, when none are stored, asks the provider for older history.</summary>
    Task<ConversationHistoryOutcome> LoadOlderConversationHistoryAsync(Guid conversationId, long beforeSeq, int limit, CancellationToken ct = default);

    /// <summary>Subscribes to the push that reports a provider history fetch requested by the caller finished.</summary>
    IDisposable SubscribeConversationHistoryFetchFinished(Action<ConversationHistoryFetchFinishedSnapshot> callback);

    /// <summary>Fetches the messages of one conversation that are new or changed after the change cursor <paramref name="afterModSeq"/> (<c>0</c>: the newest page).</summary>
    Task<SyncConversationOutcome> SyncConversationAsync(
        Guid conversationId,
        long afterModSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Sends an outbound reply to the customer, quoting <paramref name="quotedMessageId"/> when one is given.</summary>
    Task<SendChannelMessageOutcome> SendChannelMessageAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        Guid? attachmentObjectId,
        IReadOnlyList<ChannelMentionWire> mentions,
        Guid? quotedMessageId,
        CancellationToken ct = default);

    /// <summary>Adds an internal note visible to agents only.</summary>
    Task<SendChannelMessageOutcome> AddInternalNoteAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default);

    /// <summary>Sets the caller's reaction on a message of a conversation; <see cref="Reaction.None"/> is refused by the server.</summary>
    Task<OpStatus> SetChannelMessageReactionAsync(Guid conversationId, Guid messageId, Reaction reaction, CancellationToken ct = default);

    /// <summary>Recalls an agent-sent Zalo message for both sides; the recalled row arrives through the channel message push.</summary>
    Task<OpStatus> RecallChannelMessageAsync(Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Subscribes to live omnichannel message pushes.</summary>
    IDisposable SubscribeChannelMessages(Action<ChannelMessageSnapshot> callback);

    /// <summary>Asks the server to have the results of a message's poll read from the provider.</summary>
    Task<RefreshChannelPollOutcome> RefreshChannelPollAsync(Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Subscribes to changes of stored polls; the callback gets copies.</summary>
    IDisposable SubscribeChannelPollChanged(Action<ChannelPollChangedSnapshot> callback);

    /// <summary>Subscribes to the end of reads this member asked for.</summary>
    IDisposable SubscribeChannelPollReadFinished(Action<ChannelPollReadFinishedSnapshot> callback);

    /// <summary>Asks for one vote. Sent once; an empty list takes the choice back.</summary>
    Task<VoteChannelPollOutcome> VoteChannelPollAsync(Guid clientRequestId, Guid conversationId, Guid messageId, int version, IReadOnlyList<int> positions, CancellationToken ct = default);

    /// <summary>Asks for one new poll in a group. Sent once.</summary>
    Task<OpStatus> CreateChannelPollAsync(Guid clientRequestId, Guid conversationId, string question, IReadOnlyList<string> options, bool multiple, bool anonymous, CancellationToken ct = default);

    /// <summary>Asks for the end of one poll. Sent once.</summary>
    Task<OpStatus> EndChannelPollAsync(Guid clientRequestId, Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Asks where an act of this member stands.</summary>
    Task<ChannelPollActionOutcome> GetChannelPollActionAsync(Guid clientRequestId, CancellationToken ct = default);

    /// <summary>Subscribes to the end of acts this member asked for.</summary>
    IDisposable SubscribeChannelPollActionFinished(Action<ChannelPollActionFinishedSnapshot> callback);
}
