// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel;

/// <summary>
/// Application service for the omnichannel inbox: channel account management, conversation sync, replies,
/// internal notes, assignment, state, and read position. Every operation re-checks permissions server-side.
/// </summary>
public interface IOmnichannelService
{
    /// <summary>Starts a Zalo QR login for the caller's organization.</summary>
    Task<StartZaloQrLoginResult> StartZaloQrLoginAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Cancels the caller's in-flight QR login.</summary>
    Task<OpStatus> CancelZaloQrLoginAsync(RequestContext context, Guid loginId, CancellationToken ct = default);

    /// <summary>Lists channel accounts.</summary>
    Task<ListChannelAccountsResult> ListChannelAccountsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Requests disconnection of a channel account.</summary>
    Task<OpStatus> DisconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Requests reconnection of a degraded channel account.</summary>
    Task<OpStatus> ReconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Appoints, replaces or clears (<see cref="Guid.Empty"/>) the manager of a channel account.</summary>
    Task<OpStatus> SetChannelAccountManagerAsync(RequestContext context, Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default);

    /// <summary>Connects a Facebook Page channel account with its (write-only) Page access token.</summary>
    Task<OpStatus> ConnectFacebookPageAsync(RequestContext context, Guid channelAccountId, string pageId, string displayName, string pageAccessToken, CancellationToken ct = default);

    /// <summary>Synchronizes the caller's conversation list.</summary>
    Task<SyncConversationsResult> SyncConversationsAsync(RequestContext context, int limit, CancellationToken ct = default);

    /// <summary>Synchronizes messages of one conversation after a sequence.</summary>
    Task<SyncConversationResult> SyncConversationAsync(
        RequestContext context,
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Sends an agent message (queues an outbound job).</summary>
    Task<AppendMessageResult> SendChannelMessageAsync(RequestContext context, SendChannelMessageCommand command, CancellationToken ct = default);

    /// <summary>Adds an internal note; never queues outbound delivery.</summary>
    Task<AppendMessageResult> AddInternalNoteAsync(
        RequestContext context,
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default);

    /// <summary>Replaces the conversation assignees.</summary>
    Task<OpStatus> SetAssigneesAsync(
        RequestContext context,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);

    /// <summary>
    /// Recalls an outbound message sent from Nx. Only the original sender or a member with the assign permission may recall,
    /// only while the message is delivered and within 24 hours. Idempotent once recalled.
    /// </summary>
    Task<OpStatus> RecallMessageAsync(RequestContext context, Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Applies the caller's reaction to a message through the provider.</summary>
    Task<OpStatus> ReactMessageAsync(
        RequestContext context,
        Guid conversationId,
        Guid messageId,
        Nx.Contracts.Omnichannel.Reaction reaction,
        CancellationToken ct = default);

    /// <summary>Signals "typing" to the customer; throttled and dropped silently, never queued durably.</summary>
    Task<OpStatus> SendTypingAsync(RequestContext context, Guid conversationId, CancellationToken ct = default);

    /// <summary>Advances the caller's read position.</summary>
    Task<OpStatus> MarkReadAsync(RequestContext context, Guid conversationId, long upToSeq, CancellationToken ct = default);
}
