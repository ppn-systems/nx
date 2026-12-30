// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Segregated workspace session port for omnichannel agent inbox capabilities.
/// </summary>
public interface IOmnichannelWorkspaceSession
{
    /// <summary>Raised when organization-shared omnichannel labels are updated.</summary>
    event Action<IReadOnlyList<ConversationLabelItem>>? OmnichannelLabelsChanged;

    /// <summary>Raised when the quick-reply catalog changed on the server and was re-listed.</summary>
    event Action<IReadOnlyList<QuickReplyTemplate>>? QuickRepliesChanged;

    /// <summary>
    /// Raised after the granted omnichannel permissions changed (permission push or re-authentication with a different set).
    /// It is not raised when a reconnect re-confirms the same grants and never carries an initial value:
    /// read <see cref="OmnichannelPermissions"/> after subscribing.
    /// </summary>
    event Action<OmnichannelPermissionSet>? OmnichannelPermissionsChanged;

    /// <summary>Gets the permissions granted to the signed-in member. Empty grants nothing (fail closed).</summary>
    OmnichannelPermissionSet OmnichannelPermissions { get; }

    /// <summary>Raised when an omnichannel conversation is created or changed by the server.</summary>
    event Action<ConversationRoomItem>? OmnichannelConversationChanged;

    /// <summary>
    /// Raised once for a conversation whose cached messages a background catch-up after a list sync changed.
    /// </summary>
    event Action<Guid>? OmnichannelMessagesCaughtUp;

    /// <summary>
    /// Raised when the server answered that a conversation no longer exists for the member. Absence from one page of
    /// the conversation list says nothing.
    /// </summary>
    event Action<Guid>? OmnichannelConversationGone;

    /// <summary>
    /// True when the signed-in member is the appointed manager of the channel account. Answers from the session's
    /// state without a network call; false for an empty or unknown id.
    /// </summary>
    bool IsChannelAccountManager(Guid channelAccountId);

    /// <summary>Sets or clears the shared manual-unread marker of an omnichannel conversation; the server re-checks the caller's right.</summary>
    Task<OpStatus> SetOmnichannelManualUnreadAsync(Guid roomId, bool unread, CancellationToken ct = default);

    /// <summary>Gets the agent availability calls. Null means unsupported (offline showcase) and the UI hides the feature.</summary>
    IAgentAvailabilityClient? AgentAvailabilityClient { get; }

    /// <summary>Gets the deal and task calls. Null means unsupported and the UI hides sales care.</summary>
    ICustomerCareClient? CustomerCareClient { get; }

    /// <summary>The book of all customers, or <see langword="null"/> where there is none.</summary>
    ICustomerBook? CustomerBook { get; }

    /// <summary>Gets the filtered inbox calls. Null means unsupported and the inbox filters only what the device holds.</summary>
    IInboxClient? InboxClient { get; }

    /// <summary>Gets the manual channel friend request calls. Null means unsupported (offline showcase) and the UI hides the entry.</summary>
    IChannelFriendRequestClient? FriendRequestClient { get; }

    /// <summary>Gets the read-only group participants call. Null means unsupported (offline showcase) and the UI hides the section.</summary>
    IGroupParticipantClient? GroupParticipantClient { get; }

    /// <summary>Gets the older-history call of omnichannel conversations. Null means unsupported (offline showcase) and the UI hides the strip.</summary>
    IConversationHistoryClient? ConversationHistoryClient { get; }

    /// <summary>
    /// Makes a conversation known that the loaded list may not hold. A held one is returned without a request; any other
    /// is asked for and then raised through <see cref="OmnichannelConversationChanged"/>. <see cref="OpStatus.NotFound"/>
    /// when it can no longer be seen, <see cref="OpStatus.Unavailable"/> without an answer; the room is set only with
    /// <see cref="OpStatus.Ok"/>.
    /// </summary>
    Task<(OpStatus Status, ConversationRoomItem? Room)> MakeOmnichannelConversationKnownAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>
    /// True when the last <see cref="IChatWorkspaceSession.LoadRoomsAsync"/> got no answer about the customer
    /// conversations, so that the ones it returned are only what this device had stored.
    /// </summary>
    bool LastConversationListLoadFailed { get; }

    /// <summary>
    /// True only when the server has answered which channel accounts there are and none of them is connected. False
    /// while that is not known, also for a member who may not read the accounts. <see cref="ChannelAccountNoticesChanged"/>
    /// is raised when it may have changed.
    /// </summary>
    bool HasNoChannelAccount { get; }

    /// <summary>Raised when the channel accounts that need a manager's attention changed.</summary>
    event Action<IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged;

    /// <summary>
    /// Gets the channel accounts that need to be signed in again. Always empty for members without channel
    /// account management. Answers from the session's state without a network call.
    /// </summary>
    Task<IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default);

    /// <summary>
    /// The display name of a channel account, or <see langword="null"/> when the session does not know it. Answers from the
    /// session's state without a network call.
    /// </summary>
    string? FindChannelAccountName(Guid channelAccountId);

    /// <summary>Loads omnichannel quick replies triggered by <c>/</c>.</summary>
    Task<LoadQuickRepliesResult> LoadQuickRepliesAsync(CancellationToken ct = default);

    /// <summary>Replaces the list of organization agents assigned to an omnichannel customer conversation.</summary>
    Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
        Guid roomId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);

    /// <summary>Updates the display name and phone number of the contact of an omnichannel conversation.</summary>
    Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
        Guid roomId,
        string customerName,
        string customerPhone,
        CancellationToken ct = default);

    /// <summary>
    /// The other customers with the phone number of the contact <paramref name="contactId"/>, the latest conversation first.
    /// Empty also when there was no answer.
    /// </summary>
    Task<IReadOnlyList<PhoneDuplicateItem>> ListPhoneDuplicatesAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Folds the contacts <paramref name="sourceContactIds"/> into the contact of the omnichannel conversation
    /// <paramref name="roomId"/> (the survivor). Conversations, tags and notes of the sources move to the survivor.
    /// </summary>
    Task<OpStatus> MergeOmnichannelCustomersAsync(Guid roomId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default);

    /// <summary>Loads the agent-visible phone number of the contact of an omnichannel conversation.</summary>
    Task<(OpStatus Status, string Phone)> LoadOmnichannelContactAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>
    /// Creates (<see cref="Guid.Empty"/> id) or updates a canned omnichannel quick reply. Returns the re-fetched
    /// list on success and the unchanged list otherwise.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
        Guid id,
        QuickReplyScope scope,
        string shortcut,
        string title,
        string content,
        CancellationToken ct = default);

    /// <summary>Deletes a canned omnichannel quick reply template by id.</summary>
    Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
        Guid id,
        CancellationToken ct = default);

    /// <summary>Loads organization-shared omnichannel labels.</summary>
    Task<IReadOnlyList<ConversationLabelItem>> LoadOmnichannelLabelsAsync(CancellationToken ct = default);

    /// <summary>Creates or updates an organization-shared omnichannel label and its assigned conversation IDs.</summary>
    Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertOmnichannelLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default);

    /// <summary>Deletes an organization-shared omnichannel label.</summary>
    Task<OpStatus> DeleteOmnichannelLabelAsync(Guid labelId, CancellationToken ct = default);

    /// <summary>Replaces the organization-shared omnichannel labels assigned to <paramref name="roomId"/>.</summary>
    Task<OpStatus> SetOmnichannelRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default);
}
