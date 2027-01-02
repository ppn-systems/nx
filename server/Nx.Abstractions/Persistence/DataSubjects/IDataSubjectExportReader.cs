// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.DataSubjects;

/// <summary>Organization-scoped read port for the data-subject export (every statement carries <c>organization_id</c> under forced RLS).</summary>
public interface IDataSubjectExportReader
{
    /// <summary>Reads the exported profile of a member, or null when the member does not exist.</summary>
    Task<DataSubjectExportProfile?> GetExportProfileAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's room memberships.</summary>
    Task<IReadOnlyList<DataSubjectExportMembership>> ListExportMembershipsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Keyset page of authored messages ordered by <c>(created_at, id)</c>, strictly after the given position (recalled and expired rows included).</summary>
    Task<IReadOnlyList<DataSubjectExportMessage>> ListExportMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset afterCreatedAt,
        Guid afterMessageId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Lists attachment metadata (uploaded by the member or attached to a message they authored).</summary>
    Task<IReadOnlyList<DataSubjectExportAttachment>> ListExportAttachmentsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists audit rows where the member is actor or target.</summary>
    Task<IReadOnlyList<DataSubjectExportAuditEvent>> ListExportAuditEventsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's votes; the choice and the time of a vote on an anonymous poll are left out.</summary>
    Task<IReadOnlyList<DataSubjectExportPollVote>> ListExportPollVotesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the polls the member created, with their options.</summary>
    Task<IReadOnlyList<DataSubjectExportPoll>> ListExportPollsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the board items the member created, those of deleted rooms included.</summary>
    Task<IReadOnlyList<DataSubjectExportBoardItem>> ListExportBoardItemsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the friend requests the member sent or received; a received one carries no greeting and no source.</summary>
    Task<IReadOnlyList<DataSubjectExportFriendRequest>> ListExportFriendRequestsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the votes, ends and creates of platform polls the member asked for.</summary>
    Task<IReadOnlyList<DataSubjectExportPollAction>> ListExportPollActionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's private conversation labels.</summary>
    Task<IReadOnlyList<DataSubjectExportConversationLabel>> ListExportConversationLabelsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's reactions to messages.</summary>
    Task<IReadOnlyList<DataSubjectExportReaction>> ListExportReactionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's privacy-notice acknowledgements.</summary>
    Task<IReadOnlyList<DataSubjectExportAck>> ListExportAcknowledgementsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the customer waits the member ended.</summary>
    Task<IReadOnlyList<DataSubjectExportAnsweredWait>> ListExportAnsweredWaitsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's reply counts per quarter hour.</summary>
    Task<IReadOnlyList<DataSubjectExportReplyCount>> ListExportReplyCountsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's device sessions (no token hashes).</summary>
    Task<IReadOnlyList<DataSubjectExportSession>> ListExportSessionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's personal quick replies; organization-wide ones are not the member's data.</summary>
    Task<IReadOnlyList<DataSubjectExportQuickReply>> ListExportQuickRepliesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's own pipelines of deals; shared ones are not the member's data.</summary>
    Task<IReadOnlyList<DataSubjectExportDealPipeline>> ListExportDealPipelinesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the announcements the member wrote.</summary>
    Task<IReadOnlyList<DataSubjectExportAnnouncement>> ListExportAnnouncementsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the announcements the member closed or confirmed.</summary>
    Task<IReadOnlyList<DataSubjectExportAnnouncementReceipt>> ListExportAnnouncementReceiptsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Keyset page of the group messages one provider user authored on one channel account, ordered by <c>(created_at, id)</c> (recalled rows included).</summary>
    Task<IReadOnlyList<DataSubjectExportGroupMessage>> ListGroupSenderMessagesAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        DateTimeOffset afterCreatedAt,
        Guid afterMessageId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Keyset page of the outbound @mentions that address one provider user in group conversations of one channel account, ordered by <c>(message id, ordinal)</c>. Ids and offsets only.</summary>
    Task<IReadOnlyList<DataSubjectExportGroupMention>> ListGroupMentionsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        Guid afterMessageId,
        short afterOrdinal,
        int limit,
        CancellationToken ct);

    /// <summary>Lists the contact and every contact merged into it, or, for a merged id, the same of the contact it was merged into.</summary>
    Task<IReadOnlyList<DataSubjectExportContact>> ListExportContactsAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default);

    /// <summary>Lists the channel identities of the contacts.</summary>
    Task<IReadOnlyList<DataSubjectExportContactIdentity>> ListExportContactIdentitiesAsync(OrganizationId organizationId, Guid[] contactIds, CancellationToken ct = default);

    /// <summary>Lists the direct conversations of the contacts; group conversations are left out.</summary>
    Task<IReadOnlyList<DataSubjectExportContactConversation>> ListExportContactConversationsAsync(OrganizationId organizationId, Guid[] contactIds, CancellationToken ct = default);

    /// <summary>Keyset page of messages, or of internal notes, ordered by <c>(conversation_id, seq)</c>.</summary>
    Task<IReadOnlyList<DataSubjectExportContactMessage>> ListExportContactMessagesAsync(
        OrganizationId organizationId,
        Guid[] conversationIds,
        bool internalNotes,
        Guid afterConversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Keyset page of the files of messages and notes, ordered by <c>(conversation_id, seq)</c>.</summary>
    Task<IReadOnlyList<DataSubjectExportContactAttachment>> ListExportContactAttachmentsAsync(
        OrganizationId organizationId,
        Guid[] conversationIds,
        Guid afterConversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Lists the tags of the conversations.</summary>
    Task<IReadOnlyList<DataSubjectExportContactTag>> ListExportContactTagsAsync(OrganizationId organizationId, Guid[] conversationIds, CancellationToken ct = default);

    /// <summary>Keyset page of the deals of the contacts, ordered by id.</summary>
    Task<IReadOnlyList<DataSubjectExportContactDeal>> ListExportContactDealsAsync(OrganizationId organizationId, Guid[] contactIds, Guid afterDealId, int limit, CancellationToken ct = default);

    /// <summary>Keyset page of the follow-ups of the contacts, ordered by id.</summary>
    Task<IReadOnlyList<DataSubjectExportContactFollowUp>> ListExportContactFollowUpsAsync(OrganizationId organizationId, Guid[] contactIds, Guid afterFollowUpId, int limit, CancellationToken ct = default);

    /// <summary>Reads the friend request cards of direct conversations after one position.</summary>
    Task<IReadOnlyList<DataSubjectExportContactFriendRequest>> ListExportContactFriendRequestsAsync(OrganizationId organizationId, Guid[] conversationIds, Guid afterConversationId, long afterSeq, int limit, CancellationToken ct = default);

    /// <summary>Lists the members the member has as contacts.</summary>
    Task<IReadOnlyList<DataSubjectExportFriendship>> ListExportFriendshipsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the room invitations the member sent or received.</summary>
    Task<IReadOnlyList<DataSubjectExportRoomInvitation>> ListExportRoomInvitationsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's push registrations (no token).</summary>
    Task<IReadOnlyList<DataSubjectExportDevice>> ListExportDevicesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the organization units the member is in.</summary>
    Task<IReadOnlyList<DataSubjectExportOrganizationUnit>> ListExportOrganizationUnitsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the pipelines of deals the member is listed on.</summary>
    Task<IReadOnlyList<DataSubjectExportPipelineMembership>> ListExportPipelineMembershipsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's availability as an agent.</summary>
    Task<IReadOnlyList<DataSubjectExportAgentAvailability>> ListExportAgentAvailabilityAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Lists the member's places in distribution.</summary>
    Task<IReadOnlyList<DataSubjectExportAgentPlace>> ListExportAgentPlacesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Keyset page of the member's mentions, ordered by <c>(created_at, room_id, seq)</c>.</summary>
    Task<IReadOnlyList<DataSubjectExportMention>> ListExportMentionsAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset afterCreatedAt, Guid afterRoomId, long afterSeq, int limit, CancellationToken ct = default);

    /// <summary>Keyset page of the messages the member hid, ordered by message id.</summary>
    Task<IReadOnlyList<DataSubjectExportHiddenMessage>> ListExportHiddenMessagesAsync(OrganizationId organizationId, MemberId memberId, Guid afterMessageId, int limit, CancellationToken ct = default);

    /// <summary>Keyset page of how far the member read customer conversations, ordered by conversation id.</summary>
    Task<IReadOnlyList<DataSubjectExportConversationRead>> ListExportConversationReadsAsync(OrganizationId organizationId, MemberId memberId, Guid afterConversationId, int limit, CancellationToken ct = default);

    /// <summary>Keyset page of the steps of the deals of the contacts, ordered by <c>(deal_id, id)</c>.</summary>
    Task<IReadOnlyList<DataSubjectExportContactDealStep>> ListExportContactDealStepsAsync(OrganizationId organizationId, Guid[] contactIds, Guid afterDealId, Guid afterStepId, int limit, CancellationToken ct = default);

    /// <summary>Lists the merges into the contacts.</summary>
    Task<IReadOnlyList<DataSubjectExportContactMerge>> ListExportContactMergesAsync(OrganizationId organizationId, Guid[] contactIds, CancellationToken ct = default);

    /// <summary>Lists the data-subject requests about the contacts, without the one being built.</summary>
    Task<IReadOnlyList<DataSubjectExportContactRequest>> ListExportContactRequestsAsync(OrganizationId organizationId, Guid[] contactIds, Guid currentRequestId, CancellationToken ct = default);
}
