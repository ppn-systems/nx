// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Segregated client socket port for the omnichannel inbox (conversations, replies, notes,
/// assignment, state, read marks and live events).
/// </summary>
public interface IOmnichannelSocketClient
{
    /// <summary>Synchronizes the conversations visible to the caller.</summary>
    Task<SyncOmniConversationsOutcome> SyncOmniConversationsAsync(int limit, CancellationToken ct = default);

    /// <summary>Fetches messages of one conversation with a sequence greater than <paramref name="afterSeq"/>.</summary>
    Task<SyncOmniConversationOutcome> SyncOmniConversationAsync(
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Sends an outbound reply to the customer.</summary>
    Task<SendOmniMessageOutcome> SendOmniReplyAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default);

    /// <summary>Adds an internal note visible to agents only.</summary>
    Task<SendOmniMessageOutcome> AddOmniInternalNoteAsync(
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default);

    /// <summary>Replaces the assignee list of a conversation.</summary>
    Task<OpStatus> SetOmniConversationAssigneesAsync(
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);

    /// <summary>Sets the open/pending/resolved state of a conversation.</summary>
    Task<OpStatus> SetOmniConversationStateAsync(
        Guid conversationId,
        OmniConversationState state,
        CancellationToken ct = default);

    /// <summary>Marks a conversation read up to <paramref name="upToSeq"/>.</summary>
    Task<OpStatus> MarkOmniConversationReadAsync(
        Guid conversationId,
        long upToSeq,
        CancellationToken ct = default);

    /// <summary>Subscribes to live omnichannel message pushes.</summary>
    IDisposable SubscribeOmniMessages(Action<OmniMessageSnapshot> callback);

    /// <summary>Subscribes to live omnichannel conversation change pushes.</summary>
    IDisposable SubscribeOmniConversationChanges(Action<OmniConversationSnapshot> callback);
}
