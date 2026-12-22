// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Omnichannel;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Segregated client socket port for the omnichannel inbox (conversations, replies, notes,
/// assignment, state, read marks and live events).
/// </summary>
public interface IOmnichannelSocketClient
{
    /// <summary>Synchronizes the conversations visible to the caller.</summary>
    Task<SyncConversationsOutcome> SyncConversationsAsync(int limit, CancellationToken ct = default);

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

    /// <summary>Replaces the assignee list of a conversation.</summary>
    Task<OpStatus> SetConversationAssigneesAsync(
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);

    /// <summary>Sets the caller's reaction on a message of a conversation; <see cref="Reaction.None"/> is refused by the server.</summary>
    Task<OpStatus> ReactMessageAsync(Guid conversationId, Guid messageId, Reaction reaction, CancellationToken ct = default);

    /// <summary>Recalls an agent-sent Zalo message for both sides; the recalled row arrives through the channel message push.</summary>
    Task<OpStatus> RecallChannelMessageAsync(Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Sets a pin, mute or manual-unread marker on a conversation; the server re-checks the caller's right.</summary>
    Task<OpStatus> SetConversationMarkerAsync(Guid conversationId, ConversationMarkerKind kind, bool enabled, long muteUntilUnixMs, CancellationToken ct = default);

    /// <summary>Marks a conversation read up to <paramref name="upToSeq"/>.</summary>
    Task<OpStatus> MarkConversationReadAsync(
        Guid conversationId,
        long upToSeq,
        CancellationToken ct = default);

    /// <summary>Subscribes to live omnichannel message pushes.</summary>
    IDisposable SubscribeChannelMessages(Action<ChannelMessageSnapshot> callback);

    /// <summary>Subscribes to live omnichannel conversation change pushes.</summary>
    IDisposable SubscribeConversationChanges(Action<ConversationSnapshot> callback);

    /// <summary>Subscribes to live conversation marker (pin, mute, manual-unread) pushes.</summary>
    IDisposable SubscribeConversationMarkerChanges(Action<ConversationMarkerSnapshot> callback);

    /// <summary>Lists the organization's channel accounts; the state reason is empty unless the caller can manage them.</summary>
    Task<ListChannelAccountsOutcome> ListChannelAccountsAsync(CancellationToken ct = default);

    /// <summary>Subscribes to live channel account state pushes.</summary>
    IDisposable SubscribeChannelAccountStatusChanges(Action<ChannelAccountSnapshot> callback);

    /// <summary>Lists the organization tag catalog.</summary>
    Task<ListTagsOutcome> ListTagsAsync(bool includeArchived, CancellationToken ct = default);

    /// <summary>Creates (empty id) or renames/recolors a tag.</summary>
    Task<UpsertTagOutcome> UpsertTagAsync(Guid tagId, string name, uint colorArgb, CancellationToken ct = default);

    /// <summary>Archives or restores a tag.</summary>
    Task<OpStatus> ArchiveTagAsync(Guid tagId, bool archived, CancellationToken ct = default);

    /// <summary>Replaces the full tag set of one conversation.</summary>
    Task<OpStatus> SetConversationTagsAsync(Guid conversationId, IReadOnlyList<Guid> tagIds, CancellationToken ct = default);

    /// <summary>Adds and removes tags on many conversations all-or-nothing.</summary>
    Task<OpStatus> BulkTagConversationsAsync(
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        CancellationToken ct = default);

    /// <summary>Lists organization quick replies plus the caller's personal ones.</summary>
    Task<ListQuickRepliesOutcome> ListQuickRepliesAsync(CancellationToken ct = default);

    /// <summary>Creates (empty id) or updates a quick reply.</summary>
    Task<UpsertQuickReplyTemplateOutcome> UpsertQuickReplyTemplateAsync(QuickReplySnapshot draft, CancellationToken ct = default);

    /// <summary>Deletes a quick reply.</summary>
    Task<OpStatus> DeleteQuickReplyTemplateAsync(Guid quickReplyId, CancellationToken ct = default);

    /// <summary>Fetches a contact profile.</summary>
    Task<GetChannelContactOutcome> GetChannelContactAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>Updates the agent display-name override and phone of a contact (empty clears).</summary>
    Task<OpStatus> UpdateChannelContactAsync(Guid contactId, string displayName, string phone, CancellationToken ct = default);

    /// <summary>Folds up to ten other contacts into <paramref name="targetContactId"/> (the survivor); conversations, tags and notes follow.</summary>
    Task<OpStatus> MergeChannelContactsAsync(Guid targetContactId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default);

    /// <summary>Subscribes to tag catalog change pushes.</summary>
    IDisposable SubscribeTagsChanged(Action<IReadOnlyList<TagSnapshot>> callback);

    /// <summary>Subscribes to quick-reply change hints (clients re-list).</summary>
    IDisposable SubscribeQuickRepliesChanged(Action<QuickReplyScope> callback);

    /// <summary>Subscribes to contact profile change pushes.</summary>
    IDisposable SubscribeChannelContactChanged(Action<ChannelContactSnapshot> callback);

    /// <summary>Starts a QR login on <paramref name="kind"/>; <see cref="Guid.Empty"/> adds a new account.</summary>
    Task<StartQrLoginOutcome> StartQrLoginAsync(ChannelKind kind, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Cancels a running QR login of the caller.</summary>
    Task<OpStatus> CancelQrLoginAsync(Guid loginId, CancellationToken ct = default);

    /// <summary>Disconnects a channel account (queued; the result is a later state change).</summary>
    Task<OpStatus> DisconnectChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Reconnects a degraded channel account (queued; the result is a later state change).</summary>
    Task<OpStatus> ReconnectChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Appoints or clears (<see cref="Guid.Empty"/>) the manager of a channel account; needs channel account management.</summary>
    Task<OpStatus> SetChannelAccountManagerAsync(Guid channelAccountId, Guid managerMemberId, CancellationToken ct = default);

    /// <summary>Connects an account linked by access token (or replaces the token of an existing one); the token is write-only and never returned.</summary>
    Task<OpStatus> ConnectAccessTokenAccountAsync(ChannelKind kind, Guid channelAccountId, string externalAccountId, string displayName, string accessToken, CancellationToken ct = default);

    /// <summary>Subscribes to QR login progress pushes of the caller.</summary>
    IDisposable SubscribeQrLoginUpdated(Action<QrLoginSnapshot> callback);

    /// <summary>Fetches the routing settings of a channel account.</summary>
    Task<GetRoutingSettingsOutcome> GetRoutingSettingsAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Replaces the routing settings of a channel account.</summary>
    Task<OpStatus> SetRoutingSettingsAsync(RoutingSettingsSnapshot settings, bool applyNewWeightsNow, CancellationToken ct = default);

    /// <summary>Restarts the round-robin cycle of a channel account.</summary>
    Task<OpStatus> ResetRoutingCycleAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Subscribes to routing settings change hints (carries the channel account id).</summary>
    IDisposable SubscribeRoutingSettingsChanged(Action<Guid> callback);

    /// <summary>Lists the receive status of the caller and every routing-pool agent.</summary>
    Task<ListAgentAvailabilityOutcome> ListAgentAvailabilityAsync(CancellationToken ct = default);

    /// <summary>Sets an agent receive status; <see cref="Guid.Empty"/> targets the caller.</summary>
    Task<OpStatus> SetAgentAvailabilityAsync(Guid memberId, AgentAvailability availability, CancellationToken ct = default);

    /// <summary>Subscribes to agent availability change pushes.</summary>
    IDisposable SubscribeAgentAvailabilityChanged(Action<AgentAvailabilitySnapshot> callback);

    /// <summary>Loads stored messages older than <paramref name="beforeSeq"/> (which may be negative) or, when none are stored, asks the provider for older history.</summary>
    Task<ConversationHistoryOutcome> LoadOlderConversationHistoryAsync(Guid conversationId, long beforeSeq, int limit, CancellationToken ct = default);

    /// <summary>Subscribes to the push that reports a provider history fetch requested by the caller finished.</summary>
    IDisposable SubscribeConversationHistoryFetchFinished(Action<ConversationHistoryFetchFinishedSnapshot> callback);
}
