// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Polls;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Omnichannel.Polls;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbound;

/// <summary>
/// PostgreSQL implementation of <see cref="IInboundMessageStore"/> for applying inbound provider messages, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed partial class PostgresInboundMessageStore : IInboundMessageStore
{
    private const int MaxApplyAttempts = 4;

    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresInboundMessageStore"/>.</summary>
    public PostgresInboundMessageStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<ApplyInboundResult> ApplyInboundMessageAsync(
        OrganizationId organizationId,
        InboundMessageInput input,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        for (int attempt = 0; attempt < MaxApplyAttempts; attempt++)
        {
            ApplyInboundResult? result = await this.TryApplyAsync(organizationId, input, ct).ConfigureAwait(false);
            if (result is not null)
            {
                return result.Value;
            }
        }

        throw new InvalidOperationException("The conversation kept changing while an inbound message was applied.");
    }

    // Returns null when a new conversation could not be created on a settled contact: the contact was merged or erased, or
    // another message created the conversation first. Nothing is stored then, and the caller starts over.
    private async Task<ApplyInboundResult?> TryApplyAsync(
        OrganizationId organizationId,
        InboundMessageInput input,
        CancellationToken ct)
    {
        // The organization pin travels with the first command, the identity lookup.
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            DateTimeOffset sentAt = input.SentAt.ToUniversalTime();

            Guid contactId = await EnsureContactAsync(session, organizationId, input, now, ct).ConfigureAwait(false);

            LockedConversation? existing = await LockConversationAsync(session, organizationId, input, ct).ConfigureAwait(false);
            bool newConversation = existing is null;
            if (newConversation)
            {
                if (!await TryLockLiveContactAsync(session, organizationId, contactId, ct).ConfigureAwait(false)
                    || !await TryInsertConversationAsync(session, organizationId, input, contactId, now, ct).ConfigureAwait(false))
                {
                    return null;
                }

                existing = await LockConversationAsync(session, organizationId, input, ct).ConfigureAwait(false);
            }

            LockedConversation conversation = existing ?? throw new InvalidOperationException("The conversation vanished during inbound message apply.");
            if (conversation.Kind != input.Kind)
            {
                // A group id and a user id share the thread key space; never mix kinds in one conversation.
                throw new InvalidOperationException("conversation_kind_mismatch");
            }

            Guid conversationId = conversation.Id;
            long lastSeq = conversation.LastSeq;
            // The conversation's own contact: a merge committed while this waited for the lock has moved it.
            contactId = conversation.ContactId;

            // A later event of a known poll (a vote, the end of it) is no message. The poll's own message again is a replay.
            if (input.Poll is { } known
                && await MarkKnownPollAsync(session, organizationId, conversationId, known, input.ProviderMessageId, sentAt, ct).ConfigureAwait(false) is { } of)
            {
                await session.CommitAsync(ct).ConfigureAwait(false);
                return new ApplyInboundResult(false, conversationId, of.Seq, of.MessageId, InboundPlacement.Appended, false, input.Kind, input.IsSelf);
            }

            // A vote on a poll Nx never saw places the card: one unread mark, but nobody waits for an answer to it.
            bool customerWrote = !input.IsSelf && input.Poll is not { Created: false };

            InboundPlacementDecision placement = InboundPlacementPolicy.Decide(
                sentAt,
                lastSeq > 0 ? await ReadFirstStoredEdgeAsync(session, organizationId, conversationId, ct).ConfigureAwait(false) : null);
            bool prepended = placement.Placement == InboundPlacement.Prepended;
            long seq = InboundPlacementPolicy.Allocate(placement, lastSeq);
            Guid messageId = Guid.CreateVersion7();
            short direction = (short)(input.IsSelf ? MessageDirection.Outbound : MessageDirection.Inbound);
            short delivery = (short)(input.IsSelf ? DeliveryState.Sent : DeliveryState.None);

            bool created;
            using (NpgsqlCommand insert = new(InboundMessageSql.InsertProviderMessage, session.Connection, session.Transaction))
            {
                insert.AddValue(organizationId.Value);
                insert.AddValue(conversationId);
                insert.AddValue(seq);
                insert.AddValue(messageId);
                insert.AddValue(direction);
                insert.AddValue(input.ProviderMessageId);
                insert.AddValue(input.Body);
                insert.AddValue(input.AttachmentObjectId);
                insert.AddValue(input.AttachmentFileName);
                insert.AddValue(input.AttachmentContentType);
                insert.AddValue(input.AttachmentSizeBytes);
                insert.AddValue(delivery);
                insert.AddValue(sentAt);
                insert.AddValue(string.IsNullOrEmpty(input.ProviderCliMessageId) ? null : input.ProviderCliMessageId);
                insert.AddValue(string.IsNullOrEmpty(input.QuotedProviderMessageId) ? null : input.QuotedProviderMessageId);
                insert.AddValue(string.IsNullOrEmpty(input.SenderProviderUserId) ? null : input.SenderProviderUserId);
                insert.AddValue(string.IsNullOrEmpty(input.SenderDisplayName) ? null : input.SenderDisplayName);

                object? inserted = await insert.ExecuteScalarAsync(ct).ConfigureAwait(false);
                created = inserted is not null;
            }

            if (!created)
            {
                // Replay: return the original message and perform no derived effects (a missing cli id is back-filled).
                if (!string.IsNullOrEmpty(input.ProviderCliMessageId))
                {
                    using NpgsqlCommand fill = new(InboundMessageSql.FillProviderCliMessageId, session.Connection, session.Transaction);
                    fill.AddValue(organizationId.Value);
                    fill.AddValue(conversationId);
                    fill.AddValue(input.ProviderMessageId);
                    fill.AddValue(input.ProviderCliMessageId);
                    _ = await fill.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                using NpgsqlCommand find = new(InboundMessageSql.FindMessageByProviderId, session.Connection, session.Transaction);
                find.AddValue(organizationId.Value);
                find.AddValue(conversationId);
                find.AddValue(input.ProviderMessageId);

                long replaySeq;
                Guid replayId;
                NpgsqlDataReader findReader = await find.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (findReader.ConfigureAwait(false))
                {
                    _ = await findReader.ReadAsync(ct).ConfigureAwait(false);
                    replaySeq = findReader.GetInt64(0);
                    replayId = findReader.GetGuid(1);
                }

                await session.CommitAsync(ct).ConfigureAwait(false);
                return new ApplyInboundResult(false, conversationId, replaySeq, replayId, InboundPlacement.Appended, false, input.Kind, input.IsSelf);
            }

            if (input.Poll is { } poll)
            {
                using NpgsqlCommand mirror = new(ChannelPollSql.Insert, session.Connection, session.Transaction);
                mirror.AddValue(organizationId.Value);
                mirror.AddValue(conversationId);
                mirror.AddValue(seq);
                mirror.AddValue(poll.ProviderPollId);
                mirror.AddValue(sentAt);
                _ = await mirror.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (prepended)
            {
                // Older than everything stored: no unread, waiting state, routing, identity or phone effects. The customer
                // did write at that time, so the reply window counts it.
                if (customerWrote)
                {
                    using NpgsqlCommand window = new(InboundMessageSql.RaiseLastInbound, session.Connection, session.Transaction);
                    window.AddValue(organizationId.Value);
                    window.AddValue(conversationId);
                    window.AddValue(sentAt);
                    window.AddValue(now);
                    _ = await window.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await session.CommitAsync(ct).ConfigureAwait(false);
                return new ApplyInboundResult(true, conversationId, seq, messageId, InboundPlacement.Prepended, false, input.Kind, input.IsSelf);
            }

            bool contactChanged = false;
            bool hasName = !string.IsNullOrWhiteSpace(input.DisplayName);
            if (input.Kind == ChannelConversationKind.Group)
            {
                // The group contact carries the group title only: never a sender's name, avatar or phone.
                if (hasName)
                {
                    using NpgsqlCommand title = new(InboundMessageSql.UpdateContactProviderName, session.Connection, session.Transaction);
                    title.AddValue(organizationId.Value);
                    title.AddValue(contactId);
                    title.AddValue(input.DisplayName);
                    title.AddValue(now);
                    contactChanged = await title.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0 && seq > 1;
                }

                if (input.GroupMemberCount > 0)
                {
                    using NpgsqlCommand members = new(InboundMessageSql.UpdateGroupMemberCount, session.Connection, session.Transaction);
                    members.AddValue(organizationId.Value);
                    members.AddValue(conversationId);
                    members.AddValue(input.GroupMemberCount);
                    _ = await members.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }
            else if (!input.IsSelf)
            {
                // One round trip while the conversation is locked: the identity, then the contact's name and phone.
                using NpgsqlBatch batch = new(session.Connection, session.Transaction);
                NpgsqlBatchCommand profile = AddTo(batch, InboundMessageSql.UpdateIdentityProfile);
                profile.AddValue(organizationId.Value);
                profile.AddValue(input.ChannelAccountId);
                profile.AddValue(input.ProviderUserId);
                profile.AddValue(hasName ? input.DisplayName : string.Empty);
                profile.AddValue(input.AvatarUrl);

                NpgsqlBatchCommand? providerName = null;
                if (hasName)
                {
                    providerName = AddTo(batch, InboundMessageSql.UpdateContactCustomerName);
                    providerName.AddValue(organizationId.Value);
                    providerName.AddValue(contactId);
                    providerName.AddValue(input.DisplayName);
                    providerName.AddValue(now);
                }

                // Customer text only (never is_self: that would store the shop's own hotline); the number is never logged.
                NpgsqlBatchCommand? phone = null;
                if (VietnamesePhoneDetector.TryDetect(input.Body, out string detectedPhone))
                {
                    phone = AddTo(batch, InboundMessageSql.SetDetectedPhone);
                    phone.AddValue(organizationId.Value);
                    phone.AddValue(contactId);
                    phone.AddValue(detectedPhone);
                    phone.AddValue(now);
                }

                _ = await batch.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                // A new conversation is published with its contact, so only a later change of the name is announced.
                contactChanged = (providerName is { RecordsAffected: > 0 } && seq > 1) || phone is { RecordsAffected: > 0 };
            }

            Guid[]? cleared;

            // Last. The contact is locked before the counter row, so two transactions of one merged contact cannot deadlock.
            using (NpgsqlBatch append = new(session.Connection, session.Transaction))
            {
                NpgsqlBatchCommand hold = AddTo(append, MessageAppendSql.LockConversationContact);
                hold.AddValue(organizationId.Value);
                hold.AddValue(conversationId);
                NpgsqlBatchCommand update = AddTo(append, MessageAppendSql.UpdateConversationAfterMessage);
                update.AddValue(organizationId.Value);
                update.AddValue(conversationId);
                update.AddValue(seq);
                update.AddValue(sentAt);
                update.AddValue(customerWrote);
                update.AddValue(now);
                update.AddValue(input.IsSelf);
                update.AddValue(messageId);
                update.AddValue(null);

                NpgsqlDataReader after = await append.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (after.ConfigureAwait(false))
                {
                    // Read from the locked row and from the update, so a reopening costs no statement of its own.
                    _ = await after.NextResultAsync(ct).ConfigureAwait(false);
                    cleared = await after.ReadAsync(ct).ConfigureAwait(false)
                        && after.GetValue(0) is Guid[] { Length: 0 }
                        && conversation.Assignees.Length > 0
                        ? conversation.Assignees
                        : null;
                }
            }

            // After the update, which can clear the assignees of a resolved conversation.
            bool live = customerWrote && now - sentAt <= CustomerPushPolicy.MaxMessageAge;
            if (live)
            {
                await CustomerPushSessionQueries.QueueMessageAsync(session, organizationId, conversationId, now, ct).ConfigureAwait(false);
            }

            // Only a customer who starts a direct conversation now: not a group, and not history that is being imported.
            // A conversation that so far holds only friend request cards is started by this message.
            bool starts = newConversation
                || (live && lastSeq > 0 && conversation.NobodyWroteIn && await HoldsOnlyCardsAsync(session, organizationId, conversationId, seq, ct).ConfigureAwait(false));
            (DealRecord? openedDeal, string? dealFailure) = live && starts && input.Kind == ChannelConversationKind.Direct
                ? await TryOpenDealAsync(session, organizationId, contactId, input.ChannelAccountId, now, ct).ConfigureAwait(false)
                : (null, null);

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ApplyInboundResult(
                true, conversationId, seq, messageId, InboundPlacement.Appended, contactChanged, input.Kind, input.IsSelf, cleared, openedDeal, dealFailure);
        }
    }

    // The message of a poll the conversation already has under this provider id, after noting that something happened to it;
    // null when there is none, or when the event is that message itself.
    private static async Task<(long Seq, Guid MessageId)?> MarkKnownPollAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        InboundPoll poll,
        string providerMessageId,
        DateTimeOffset at,
        CancellationToken ct)
    {
        using NpgsqlCommand find = new(ChannelPollSql.FindByProviderPollId, session.Connection, session.Transaction);
        find.AddValue(organizationId.Value);
        find.AddValue(conversationId);
        find.AddValue(poll.ProviderPollId);

        long seq;
        Guid messageId;
        NpgsqlDataReader reader = await find.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false)
                || (!await reader.IsDBNullAsync(2, ct).ConfigureAwait(false) && string.Equals(reader.GetString(2), providerMessageId, StringComparison.Ordinal)))
            {
                return null;
            }

            seq = reader.GetInt64(0);
            messageId = reader.GetGuid(1);
        }

        using NpgsqlCommand mark = new(ChannelPollSql.MarkOutdated, session.Connection, session.Transaction);
        mark.AddValue(organizationId.Value);
        mark.AddValue(conversationId);
        mark.AddValue(seq);
        mark.AddValue(at);
        _ = await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return (seq, messageId);
    }

    // Behind a savepoint: a deal that cannot be opened is reported and never costs the message.
    private static async Task<(DealRecord? Deal, string? Failure)> TryOpenDealAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        Guid channelAccountId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        const string Savepoint = "open_deal";
        await session.Transaction.SaveAsync(Savepoint, ct).ConfigureAwait(false);
        try
        {
            await DealSessionQueries.EnsureStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
            Guid stageId = await DealSessionQueries.LockFirstStageAsync(session, organizationId, Guid.Empty, ct).ConfigureAwait(false);
            if (stageId == Guid.Empty)
            {
                return (null, "no active step");
            }

            DealRecord? deal = await DealSessionQueries
                .InsertDealAsync(session, organizationId, contactId, stageId, channelAccountId, by: null, now, ct)
                .ConfigureAwait(false);
            return (deal, null);
        }
        catch (PostgresException ex)
        {
            await session.Transaction.RollbackAsync(Savepoint, ct).ConfigureAwait(false);
            return (null, ex.SqlState);
        }
    }

    private static async Task<StoredEdge?> ReadFirstStoredEdgeAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(InboundMessageSql.GetFirstStoredMessageEdge, session.Connection, session.Transaction);
        cmd.AddValue(organizationId.Value);
        cmd.AddValue(conversationId);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? new StoredEdge(reader.GetInt64(0), await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false))
                : null;
        }
    }

    private static Task<LockedConversation?> LockConversationAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        InboundMessageInput input,
        CancellationToken ct)
        => LockConversationAsync(session, organizationId, input.ChannelAccountId, input.ProviderThreadId, ct);

    private static async Task<LockedConversation?> LockConversationAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(InboundMessageSql.LockConversationByThread, session.Connection, session.Transaction);
        cmd.AddValue(organizationId.Value);
        cmd.AddValue(channelAccountId);
        cmd.AddValue(providerThreadId);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? new LockedConversation(reader.GetGuid(0), reader.GetInt64(1), (ChannelConversationKind)(byte)reader.GetInt16(2), reader.GetGuid(3), await reader.GetFieldValueAsync<Guid[]>(4, ct).ConfigureAwait(false), reader.GetBoolean(5))
                : null;
        }
    }

    private static async Task<bool> TryLockLiveContactAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(InboundMessageSql.LockContactForNewConversation, session.Connection, session.Transaction);
        cmd.AddValue(organizationId.Value);
        cmd.AddValue(contactId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is false;
    }

    private static async Task<Guid> EnsureContactAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        InboundMessageInput input,
        DateTimeOffset now,
        CancellationToken ct,
        bool unnamed = false)
    {
        NpgsqlBatchCommand first = session.CreateFirstCommand(InboundMessageSql.FindIdentityContact);
        first.AddValue(organizationId.Value);
        first.AddValue(input.ChannelAccountId);
        first.AddValue(input.ProviderUserId);
        if (await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false) is Guid known)
        {
            return known;
        }

        // The thread id stands in for a customer's name on the first insert only; a group without a title stays unnamed.
        string firstName = !unnamed && input.Kind == ChannelConversationKind.Direct && string.IsNullOrWhiteSpace(input.DisplayName)
            ? input.ProviderThreadId
            : input.DisplayName;
        Guid contactId = Guid.CreateVersion7();
        using (NpgsqlCommand contact = new(InboundMessageSql.InsertContact, session.Connection, session.Transaction))
        {
            contact.AddValue(organizationId.Value);
            contact.AddValue(contactId);
            contact.AddValue(firstName);
            contact.AddValue(now);
            _ = await contact.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        int identityRows;
        using (NpgsqlCommand identity = new(InboundMessageSql.InsertIdentity, session.Connection, session.Transaction))
        {
            identity.AddValue(organizationId.Value);
            identity.AddValue(Guid.CreateVersion7());
            identity.AddValue(contactId);
            identity.AddValue(input.ChannelAccountId);
            identity.AddValue(input.ProviderUserId);
            identity.AddValue(firstName);
            identity.AddValue(input.AvatarUrl);
            identity.AddValue(now);
            identityRows = await identity.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        if (identityRows == 1)
        {
            return contactId;
        }

        // Lost a race against a concurrent first message from the same provider user: drop the orphan contact.
        using (NpgsqlCommand orphan = new(InboundMessageSql.DeleteContact, session.Connection, session.Transaction))
        {
            orphan.AddValue(organizationId.Value);
            orphan.AddValue(contactId);
            _ = await orphan.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        using NpgsqlCommand winner = new(InboundMessageSql.FindIdentityContact, session.Connection, session.Transaction);
        winner.AddValue(organizationId.Value);
        winner.AddValue(input.ChannelAccountId);
        winner.AddValue(input.ProviderUserId);
        return await winner.ExecuteScalarAsync(ct).ConfigureAwait(false) is Guid theirs
            ? theirs
            : throw new InvalidOperationException("Channel identity vanished during inbound message apply.");
    }

    private static async Task<bool> TryInsertConversationAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        InboundMessageInput input,
        Guid contactId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(InboundMessageSql.InsertConversation, session.Connection, session.Transaction);
        cmd.AddValue(organizationId.Value);
        cmd.AddValue(Guid.CreateVersion7());
        cmd.AddValue(input.ChannelAccountId);
        cmd.AddValue(contactId);
        cmd.AddValue(input.ProviderThreadId);
        cmd.AddValue(now);
        cmd.AddValue((short)input.Kind);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1;
    }

    private sealed record LockedConversation(Guid Id, long LastSeq, ChannelConversationKind Kind, Guid ContactId, Guid[] Assignees, bool NobodyWroteIn);

    private static NpgsqlBatchCommand AddTo(NpgsqlBatch batch, string commandText)
    {
        NpgsqlBatchCommand command = new(commandText);
        batch.BatchCommands.Add(command);
        return command;
    }
}
