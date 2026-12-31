// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Abstractions.Omnichannel;

/// <summary>
/// Application service for the omnichannel inbox: channel account management, conversation sync, replies,
/// internal notes, assignment, state, and read position. Every operation re-checks permissions server-side.
/// </summary>
public interface IOmnichannelService
{
    /// <summary>Starts a QR login; see <see cref="IChannelAccountService.StartQrLoginAsync"/>.</summary>
    Task<StartQrLoginResult> StartQrLoginAsync(RequestContext context, ChannelKind kind, Guid channelAccountId, Guid proxyId, CancellationToken ct = default);

    /// <summary>Cancels the caller's in-flight QR login.</summary>
    Task<OpStatus> CancelQrLoginAsync(RequestContext context, Guid loginId, CancellationToken ct = default);

    /// <summary>Lists channel accounts.</summary>
    Task<ListChannelAccountsResult> ListChannelAccountsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Requests disconnection of a channel account.</summary>
    Task<OpStatus> DisconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Requests reconnection of a degraded channel account.</summary>
    Task<OpStatus> ReconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Appoints, replaces or clears (<see cref="Guid.Empty"/>) the manager of a channel account.</summary>
    Task<OpStatus> SetChannelAccountManagerAsync(RequestContext context, Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default);

    /// <summary>Connects a channel account linked by access token with its (write-only) access token.</summary>
    Task<OpStatus> ConnectAccessTokenAccountAsync(RequestContext context, ChannelKind kind, Guid channelAccountId, string externalAccountId, string displayName, string accessToken, CancellationToken ct = default);

    /// <summary>Synchronizes the caller's conversation list.</summary>
    Task<SyncConversationsResult> SyncConversationsAsync(RequestContext context, int limit, CancellationToken ct = default);

    /// <summary>Reads one conversation the caller may see, with the caller's own read position.</summary>
    Task<GetConversationResult> GetConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct = default);

    /// <summary>Synchronizes the state of one conversation's messages after a change cursor.</summary>
    Task<SyncConversationResult> SyncConversationAsync(
        RequestContext context,
        Guid conversationId,
        long afterModSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Reads the people who have written in one group conversation, derived from stored inbound group messages.</summary>
    Task<GroupParticipantsResult> GetGroupParticipantsAsync(RequestContext context, Guid conversationId, CancellationToken ct = default);

    /// <summary>Loads stored messages older than a sequence or queues one provider history fetch when none are stored.</summary>
    Task<LoadOlderHistoryResult> LoadOlderHistoryAsync(RequestContext context, Guid conversationId, long beforeSeq, int limit, CancellationToken ct);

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

    /// <summary>Sets the pin, mute or manual-unread marker of a conversation.</summary>
    Task<OpStatus> SetConversationMarkerAsync(RequestContext context, Guid conversationId, ConversationMarkerChange change, CancellationToken ct = default);

    /// <summary>Recalls an agent-sent message on the provider for both sides.</summary>
    Task<OpStatus> RecallMessageAsync(RequestContext context, Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Applies the caller's reaction to a message through the provider.</summary>
    Task<OpStatus> ReactMessageAsync(
        RequestContext context,
        Guid conversationId,
        Guid messageId,
        Nx.Contracts.Omnichannel.Messages.Reaction reaction,
        CancellationToken ct = default);

    /// <summary>Advances the caller's read position.</summary>
    Task<OpStatus> MarkReadAsync(RequestContext context, Guid conversationId, long upToSeq, CancellationToken ct = default);
}
