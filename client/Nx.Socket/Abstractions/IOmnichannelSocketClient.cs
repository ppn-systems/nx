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
        ConversationState state,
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

    /// <summary>Lists the organization's channel accounts; the state reason is empty unless the caller can manage them.</summary>
    Task<ListChannelAccountsOutcome> ListChannelAccountsAsync(CancellationToken ct = default);

    /// <summary>Subscribes to live channel account state pushes.</summary>
    IDisposable SubscribeChannelAccountStatusChanges(Action<ChannelAccountSnapshot> callback);

    /// <summary>Lists the organization tag catalog.</summary>
    Task<ListOmniTagsOutcome> ListOmniTagsAsync(bool includeArchived, CancellationToken ct = default);

    /// <summary>Creates (empty id) or renames/recolors a tag.</summary>
    Task<UpsertOmniTagOutcome> UpsertOmniTagAsync(Guid tagId, string name, uint colorArgb, CancellationToken ct = default);

    /// <summary>Archives or restores a tag.</summary>
    Task<OpStatus> ArchiveOmniTagAsync(Guid tagId, bool archived, CancellationToken ct = default);

    /// <summary>Replaces the full tag set of one conversation.</summary>
    Task<OpStatus> SetOmniConversationTagsAsync(Guid conversationId, IReadOnlyList<Guid> tagIds, CancellationToken ct = default);

    /// <summary>Adds and removes tags on many conversations all-or-nothing.</summary>
    Task<OpStatus> BulkTagOmniConversationsAsync(
        IReadOnlyList<Guid> conversationIds,
        IReadOnlyList<Guid> addTagIds,
        IReadOnlyList<Guid> removeTagIds,
        CancellationToken ct = default);

    /// <summary>Lists organization quick replies plus the caller's personal ones.</summary>
    Task<ListOmniQuickRepliesOutcome> ListOmniQuickRepliesAsync(CancellationToken ct = default);

    /// <summary>Creates (empty id) or updates a quick reply.</summary>
    Task<UpsertOmniQuickReplyOutcome> UpsertOmniQuickReplyAsync(OmniQuickReplySnapshot draft, CancellationToken ct = default);

    /// <summary>Deletes a quick reply.</summary>
    Task<OpStatus> DeleteOmniQuickReplyAsync(Guid quickReplyId, CancellationToken ct = default);

    /// <summary>Fetches a contact profile.</summary>
    Task<GetOmniContactOutcome> GetOmniContactAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>Updates the agent display-name override and phone of a contact (empty clears).</summary>
    Task<OpStatus> UpdateOmniContactAsync(Guid contactId, string displayName, string phone, CancellationToken ct = default);

    /// <summary>Subscribes to tag catalog change pushes.</summary>
    IDisposable SubscribeOmniTagsChanged(Action<IReadOnlyList<OmniTagSnapshot>> callback);

    /// <summary>Subscribes to quick-reply change hints (clients re-list).</summary>
    IDisposable SubscribeOmniQuickRepliesChanged(Action<QuickReplyScope> callback);

    /// <summary>Subscribes to contact profile change pushes.</summary>
    IDisposable SubscribeOmniContactChanged(Action<OmniContactSnapshot> callback);

    /// <summary>Lists every channel account of the organization.</summary>
    Task<ListOmniChannelAccountsOutcome> ListOmniChannelAccountsAsync(CancellationToken ct = default);

    /// <summary>Starts a Zalo QR login; <see cref="Guid.Empty"/> adds a new account.</summary>
    Task<StartZaloQrLoginOutcome> StartZaloQrLoginAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Cancels a running Zalo QR login of the caller.</summary>
    Task<OpStatus> CancelZaloQrLoginAsync(Guid loginId, CancellationToken ct = default);

    /// <summary>Disconnects a channel account (queued; the result is a later state change).</summary>
    Task<OpStatus> DisconnectOmniChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Reconnects a degraded channel account (queued; the result is a later state change).</summary>
    Task<OpStatus> ReconnectOmniChannelAccountAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Subscribes to Zalo QR login progress pushes of the caller.</summary>
    IDisposable SubscribeZaloQrLoginUpdated(Action<ZaloQrLoginSnapshot> callback);

    /// <summary>Subscribes to channel account state change pushes.</summary>
    IDisposable SubscribeOmniChannelAccountStatusChanged(Action<OmniChannelAccountSnapshot> callback);

    /// <summary>Fetches the routing settings of a channel account.</summary>
    Task<GetOmniRoutingSettingsOutcome> GetOmniRoutingSettingsAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Replaces the routing settings of a channel account.</summary>
    Task<OpStatus> SetOmniRoutingSettingsAsync(OmniRoutingSettingsSnapshot settings, bool applyNewWeightsNow, CancellationToken ct = default);

    /// <summary>Restarts the round-robin cycle of a channel account.</summary>
    Task<OpStatus> ResetOmniRoutingCycleAsync(Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Subscribes to routing settings change hints (carries the channel account id).</summary>
    IDisposable SubscribeOmniRoutingSettingsChanged(Action<Guid> callback);
}
