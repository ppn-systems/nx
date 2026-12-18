// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Storage;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Persistence port for omnichannel accounts, conversations, messages, and the connector inbox/outbox.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IOmnichannelStore
{
    /// <summary>Lists registered channel accounts of <paramref name="kind"/> across all organizations (ids only).</summary>
    Task<IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)>> ListRegisteredChannelAccountsAsync(
        ChannelKind kind,
        CancellationToken ct = default);

    /// <summary>Lists all organization identifiers for fallback sweeps.</summary>
    Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default);

    /// <summary>Creates or updates a channel account (and its global registry row in the same transaction).</summary>
    Task<ChannelAccountRecord> UpsertChannelAccountAsync(ChannelAccountRecord account, CancellationToken ct = default);

    /// <summary>Gets one channel account, or <see langword="null"/>.</summary>
    Task<ChannelAccountRecord?> GetChannelAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Finds the channel account of the organization that owns the external account uid, or <see langword="null"/>.</summary>
    Task<ChannelAccountRecord?> FindChannelAccountByExternalUidAsync(OrganizationId organizationId, ChannelKind kind, string externalAccountUid, CancellationToken ct = default);

    /// <summary>Lists channel accounts of the organization.</summary>
    Task<IReadOnlyList<ChannelAccountRecord>> ListChannelAccountsAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Sets the connection state and reason of a channel account.</summary>
    Task SetChannelAccountStateAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ChannelAccountState state,
        string reason,
        CancellationToken ct = default);

    /// <summary>Stores ciphertext session material plus the provider account uid and display name.</summary>
    Task SaveSessionMaterialAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        byte[] encryptedMaterial,
        string externalAccountUid,
        string displayName,
        CancellationToken ct = default);

    /// <summary>Gets the ciphertext session material, or <see langword="null"/>.</summary>
    Task<byte[]?> GetSessionMaterialAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Queues a raw provider event; returns <see langword="false"/> when the provider key already exists.</summary>
    Task<bool> TryEnqueueInboundEventAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerEventKey,
        string payloadJson,
        CancellationToken ct = default);

    /// <summary>Claims up to <paramref name="limit"/> unprocessed inbound events (<c>FOR UPDATE SKIP LOCKED</c>).</summary>
    Task<IReadOnlyList<InboundEventRecord>> ClaimInboundEventsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default);

    /// <summary>Marks an inbound event processed.</summary>
    Task MarkInboundEventProcessedAsync(OrganizationId organizationId, Guid eventId, CancellationToken ct = default);

    /// <summary>Releases an inbound event for retry and records the error.</summary>
    Task MarkInboundEventFailedAsync(OrganizationId organizationId, Guid eventId, string errorMessage, CancellationToken ct = default);

    /// <summary>Applies one inbound provider message exactly once (identity, contact, conversation, message) in one transaction.</summary>
    Task<ApplyInboundResult> ApplyInboundMessageAsync(OrganizationId organizationId, InboundMessageInput input, CancellationToken ct = default);

    /// <summary>Appends an agent-authored outbound message and its delivery job; returns <see langword="null"/> when the conversation does not exist.</summary>
    Task<AppendOutboundResult?> AppendOutboundMessageAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        OmniAttachment? attachment,
        Guid? quotedMessageId = null,
        CancellationToken ct = default);

    /// <summary>Appends an internal note (never creates an outbound job); returns <see langword="null"/> when the conversation does not exist.</summary>
    Task<AppendOutboundResult?> AppendInternalNoteAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        CancellationToken ct = default);

    /// <summary>Claims due outbound jobs of one channel account.</summary>
    Task<IReadOnlyList<OutboundJobRecord>> ClaimOutboundJobsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Gets the provider thread, body, and attachment reference needed to deliver one job, or <see langword="null"/>.</summary>
    Task<OutboundDispatch?> GetOutboundDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>
    /// Gets a committed <c>ChatAttachment</c> or <c>OmniMedia</c> storage object of the organization (any uploader, including none),
    /// or <see langword="null"/> when absent, uncommitted or of another purpose.
    /// </summary>
    Task<StorageObjectRecord?> GetMediaObjectAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default);

    /// <summary>Inserts a committed <c>OmniMedia</c> storage object created by a satellite (no human uploader).</summary>
    Task InsertOmniMediaObjectAsync(OrganizationId organizationId, StorageObjectRecord record, CancellationToken ct = default);

    /// <summary>Gets the avatar re-hosting state of the contact behind <paramref name="providerUserId"/>, or <see langword="null"/> when no contact exists yet.</summary>
    Task<ContactAvatarState?> GetContactAvatarStateAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        CancellationToken ct = default);

    /// <summary>Points a contact at its re-hosted avatar object and records the provider avatar hash.</summary>
    Task<bool> SetContactAvatarAsync(
        OrganizationId organizationId,
        Guid contactId,
        Guid objectId,
        string sourceHash,
        CancellationToken ct = default);

    /// <summary>Gets the storage location of the attachment of the message behind an outbound job, or <see langword="null"/>.</summary>
    Task<OutboundAttachment?> GetOutboundAttachmentAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Lists the conversations that reference a media object as a message attachment or as the avatar of their contact.</summary>
    Task<IReadOnlyList<OmniMediaReference>> ListMediaReferencesAsync(OrganizationId organizationId, Guid objectId, CancellationToken ct = default);

    /// <summary>Marks a job and its message as sent.</summary>
    Task CompleteOutboundJobAsync(
        OrganizationId organizationId,
        Guid jobId,
        string providerMessageId,
        string providerCliMessageId = "",
        CancellationToken ct = default);

    /// <summary>
    /// Queues a recall of an outbound message. Returns <see langword="null"/> when the message is not in the conversation;
    /// <see cref="EnqueueActionResult.Created"/> is <see langword="false"/> when a live recall already exists or the message is already recalled.
    /// </summary>
    Task<EnqueueActionResult?> EnqueueRecallAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        MemberId requestedByMemberId,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Queues an agent reaction on a message; returns <see langword="null"/> when the message is not in the conversation.</summary>
    Task<EnqueueActionResult?> EnqueueReactionAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        MemberId requestedByMemberId,
        Reaction reaction,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Gets the quote data of a send job (connector only), or <see langword="null"/> when the job quotes nothing usable.</summary>
    Task<QuoteDispatch?> GetQuoteDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Gets the target data of a recall or react job (connector only), or <see langword="null"/>.</summary>
    Task<ActionDispatch?> GetActionDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Marks a recall or react job as sent without touching the target message.</summary>
    Task CompleteActionJobAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Marks a message recalled; returns <see langword="false"/> when it is missing, a note, or already recalled.</summary>
    Task<bool> MarkRecalledAsync(OrganizationId organizationId, Guid messageId, DateTimeOffset at, CancellationToken ct = default);

    /// <summary>Sets the customer's or the agents' reaction; returns <see langword="false"/> when nothing changed.</summary>
    Task<bool> SetReactionAsync(
        OrganizationId organizationId,
        Guid messageId,
        Reaction reaction,
        bool byCustomer,
        CancellationToken ct = default);

    /// <summary>Marks the message with a provider id in a thread recalled (customer undo); returns <see langword="false"/> when nothing changed.</summary>
    Task<bool> MarkRecalledByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        DateTimeOffset at,
        CancellationToken ct = default);

    /// <summary>Sets the customer's reaction on the message with a provider id in a thread; returns <see langword="false"/> when nothing changed.</summary>
    Task<bool> SetReactionByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        Reaction reaction,
        CancellationToken ct = default);

    /// <summary>Gets the provider id of the latest inbound message with <c>afterSeq &lt; seq &lt;= upToSeq</c>, or <see langword="null"/>.</summary>
    Task<string?> GetLatestInboundProviderMessageIdAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterSeq,
        long upToSeq,
        CancellationToken ct = default);

    /// <summary>Fails a job permanently (<paramref name="retryAt"/> null) or schedules a retry.</summary>
    Task FailOutboundJobAsync(OrganizationId organizationId, Guid jobId, string errorMessage, DateTimeOffset? retryAt, CancellationToken ct = default);

    /// <summary>
    /// Fencing token: records that the provider call of a claimed job is about to start. Returns <see langword="true"/> only
    /// when this call moved a job that is still sending and had not started; <see langword="false"/> means the job was
    /// reclaimed, finished or started elsewhere and the caller must not send.
    /// </summary>
    Task<bool> MarkOutboundSendStartedAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Returns claimed jobs whose send never started to pending and refunds the attempt. Started jobs are untouched.</summary>
    Task ReleaseUnstartedOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, CancellationToken ct = default);

    /// <summary>
    /// Recovers stale sending jobs of one account. Never-started claims and idempotent recall/reaction jobs are requeued up to
    /// <paramref name="maxAttempts"/>; a user-visible send that had started is failed as <c>send_outcome_unknown</c>
    /// (at-most-once across a crash) and its message is marked failed.
    /// </summary>
    Task<OutboundReclaimResult> ReclaimStaleOutboundJobsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        TimeSpan claimLease,
        TimeSpan sendLease,
        int maxAttempts,
        CancellationToken ct = default);

    /// <summary>Expires pending or running connector commands that are past <c>expires_at</c> plus <paramref name="grace"/>.</summary>
    Task<int> ExpireStaleConnectorCommandsAsync(OrganizationId organizationId, ChannelKind kind, TimeSpan grace, CancellationToken ct = default);

    /// <summary>Lists the most recent conversations.</summary>
    Task<IReadOnlyList<OmniConversationRecord>> ListConversationsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default);

    /// <summary>Gets one conversation, or <see langword="null"/>.</summary>
    Task<OmniConversationRecord?> GetConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default);

    /// <summary>Gets one message by id, or <see langword="null"/>.</summary>
    Task<OmniMessageRecord?> GetMessageAsync(OrganizationId organizationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Lists messages with <c>seq &gt; afterSeq</c> in ascending order.</summary>
    Task<IReadOnlyList<OmniMessageRecord>> GetConversationMessagesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Lists recent conversations with the member's read position, unread count, and last-message preview.
    /// With <paramref name="applyVisibility"/> the inbox visibility mode of each channel account is enforced for the member.
    /// </summary>
    Task<IReadOnlyList<OmniConversationSummary>> ListConversationsForMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        int limit,
        bool applyVisibility = false,
        CancellationToken ct = default);

    /// <summary>Gets one conversation summary for a member, or <see langword="null"/>.</summary>
    Task<OmniConversationSummary?> GetConversationSummaryAsync(
        OrganizationId organizationId,
        MemberId memberId,
        Guid conversationId,
        CancellationToken ct = default);

    /// <summary>
    /// Advances the member's read position monotonically (<c>GREATEST</c>), clamped to the conversation head.
    /// Returns the stored position, or <see langword="null"/> when the conversation does not exist.
    /// </summary>
    Task<long?> MarkConversationReadAsync(
        OrganizationId organizationId,
        Guid conversationId,
        MemberId memberId,
        long upToSeq,
        CancellationToken ct = default);

    /// <summary>Replaces the assignees; returns <see langword="false"/> when the conversation does not exist.</summary>
    Task<bool> SetConversationAssigneesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);

    /// <summary>Sets the conversation state; returns <see langword="false"/> when the conversation does not exist.</summary>
    Task<bool> SetConversationStateAsync(
        OrganizationId organizationId,
        Guid conversationId,
        ConversationState state,
        CancellationToken ct = default);

    /// <summary>Gets one message by conversation sequence, or <see langword="null"/>.</summary>
    Task<OmniMessageRecord?> GetMessageBySeqAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long seq,
        CancellationToken ct = default);

    /// <summary>Creates a connector command.</summary>
    Task<ConnectorCommandRecord> CreateConnectorCommandAsync(ConnectorCommandRecord command, CancellationToken ct = default);

    /// <summary>Claims pending, unexpired commands for one connector kind.</summary>
    Task<IReadOnlyList<ConnectorCommandRecord>> ClaimConnectorCommandsAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        int limit,
        CancellationToken ct = default);

    /// <summary>Updates a command's state and result JSON.</summary>
    Task UpdateConnectorCommandAsync(
        OrganizationId organizationId,
        Guid commandId,
        ConnectorCommandState state,
        string resultJson,
        CancellationToken ct = default);

    /// <summary>Gets one connector command, or <see langword="null"/>.</summary>
    Task<ConnectorCommandRecord?> GetConnectorCommandAsync(OrganizationId organizationId, Guid commandId, CancellationToken ct = default);
}
