// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbound;

/// <summary>Applies the friend events of a channel account.</summary>
public sealed partial class PostgresInboundMessageStore
{
    /// <inheritdoc />
    public async Task<ApplyInboundResult> ApplyFriendEventAsync(OrganizationId organizationId, InboundFriendEventInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        for (int attempt = 0; attempt < MaxApplyAttempts; attempt++)
        {
            ApplyInboundResult? result = input.Kind == ChannelFriendEventKind.Requested
                ? await this.TryApplyRequestAsync(organizationId, input, ct).ConfigureAwait(false)
                : await this.ApplyFriendChangeAsync(organizationId, input, ct).ConfigureAwait(false);
            if (result is not null)
            {
                return result.Value;
            }
        }

        throw new InvalidOperationException("The conversation kept changing while a friend request was applied.");
    }

    // Everything but a request only changes what is already there: an unknown or erased person gets no contact from it.
    private async Task<ApplyInboundResult?> ApplyFriendChangeAsync(OrganizationId organizationId, InboundFriendEventInput input, CancellationToken ct)
    {
        (ChannelFriendInviteState? Close, bool? Stranger) effect = (input.Kind, input.Actor) switch
        {
            (ChannelFriendEventKind.Withdrawn, ChannelFriendActor.Person) => (ChannelFriendInviteState.NoLongerOpen, null),
            (ChannelFriendEventKind.Rejected, ChannelFriendActor.Account) => (ChannelFriendInviteState.Declined, null),
            (ChannelFriendEventKind.Added, _) => (ChannelFriendInviteState.Accepted, false),
            (ChannelFriendEventKind.Removed, _) => (null, true),
            _ => (null, null),
        };
        if (effect is (null, null))
        {
            return NothingApplied;
        }

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            LockedConversation? conversation = await LockConversationAsync(session, organizationId, input, ct).ConfigureAwait(false);
            if (conversation is null || conversation.Kind != ChannelConversationKind.Direct)
            {
                return NothingApplied;
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (effect.Close is { } state
                && await FindOpenCardAsync(session, organizationId, conversation.Id, ct).ConfigureAwait(false) is { } open)
            {
                await CloseCardAsync(session, organizationId, conversation.Id, open.Seq, state, now, ct).ConfigureAwait(false);
            }

            bool marked = effect.Stranger is { } stranger
                && await SetStrangerAsync(session, organizationId, conversation.Id, stranger, now, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ApplyInboundResult(false, conversation.Id, 0, Guid.Empty, InboundPlacement.Appended, SummaryChanged: marked);
        }
    }

    // Returns null when the conversation could not be created on a settled contact; the caller starts over.
    private async Task<ApplyInboundResult?> TryApplyRequestAsync(OrganizationId organizationId, InboundFriendEventInput input, CancellationToken ct)
    {
        // Our own request to somebody, and a request whose side the provider did not tell, is no card.
        if (input.Actor != ChannelFriendActor.Person)
        {
            return NothingApplied;
        }

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            DateTimeOffset at = (input.ProviderAt ?? now).ToUniversalTime();
            InboundMessageInput person = new()
            {
                ChannelAccountId = input.ChannelAccountId,
                ProviderThreadId = input.ProviderThreadId,
                ProviderUserId = input.ProviderThreadId,
                DisplayName = string.Empty,
                ProviderMessageId = string.Empty,
                Kind = ChannelConversationKind.Direct,
            };

            // A friend request carries no name: a new contact stays unnamed until the profile is read or the person writes.
            Guid contactId = await EnsureContactAsync(session, organizationId, person, now, ct, unnamed: true).ConfigureAwait(false);
            LockedConversation? existing = await LockConversationAsync(session, organizationId, input, ct).ConfigureAwait(false);
            if (existing is null)
            {
                if (!await TryLockLiveContactAsync(session, organizationId, contactId, ct).ConfigureAwait(false)
                    || !await TryInsertConversationAsync(session, organizationId, person, contactId, now, ct).ConfigureAwait(false))
                {
                    return null;
                }

                existing = await LockConversationAsync(session, organizationId, input, ct).ConfigureAwait(false);
            }

            LockedConversation conversation = existing ?? throw new InvalidOperationException("The conversation vanished while a friend request was applied.");
            if (conversation.Kind != ChannelConversationKind.Direct)
            {
                return NothingApplied;
            }

            OpenCard? open = await FindOpenCardAsync(session, organizationId, conversation.Id, ct).ConfigureAwait(false);
            if (await IsRepeatedRequestAsync(session, organizationId, conversation.Id, input, open, now, ct).ConfigureAwait(false))
            {
                return new ApplyInboundResult(false, conversation.Id, 0, Guid.Empty, InboundPlacement.Appended);
            }

            if (open is { } older)
            {
                await CloseCardAsync(session, organizationId, conversation.Id, older.Seq, ChannelFriendInviteState.NoLongerOpen, now, ct).ConfigureAwait(false);
            }

            long seq = conversation.LastSeq + 1;
            Guid messageId = Guid.CreateVersion7();
            using (NpgsqlCommand insert = new(InboundMessageSql.InsertProviderMessage, session.Connection, session.Transaction))
            {
                insert.AddValue(organizationId.Value);
                insert.AddValue(conversation.Id);
                insert.AddValue(seq);
                insert.AddValue(messageId);
                insert.AddValue((short)MessageDirection.Inbound);
                // No provider message id: seen, reaction, history and quote never name this row to the provider.
                _ = insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = DBNull.Value });
                insert.AddValue(input.Body);
                _ = insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = DBNull.Value });
                insert.AddValue(string.Empty);
                insert.AddValue(string.Empty);
                insert.AddValue(0L);
                insert.AddValue((short)DeliveryState.None);
                insert.AddValue(at);
                for (int i = 0; i < 4; i++)
                {
                    _ = insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = DBNull.Value });
                }

                _ = await insert.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand card = new(FriendInviteInboundSql.Insert, session.Connection, session.Transaction))
            {
                card.AddValue(organizationId.Value);
                card.AddValue(conversation.Id);
                card.AddValue(seq);
                _ = card.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)input.ControlId ?? DBNull.Value });
                _ = card.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)input.ProviderAt?.ToUniversalTime() ?? DBNull.Value });
                card.AddValue(at);
                _ = await card.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            _ = await SetStrangerAsync(session, organizationId, conversation.Id, true, now, ct).ConfigureAwait(false);

            // One unread row and nothing more: no waiting time, care count, deal, reopening or customer push.
            using (NpgsqlBatch append = new(session.Connection, session.Transaction))
            {
                NpgsqlBatchCommand hold = AddTo(append, MessageAppendSql.LockConversationContact);
                hold.AddValue(organizationId.Value);
                hold.AddValue(conversation.Id);
                NpgsqlBatchCommand update = AddTo(append, MessageAppendSql.UpdateConversationAfterMessage);
                update.AddValue(organizationId.Value);
                update.AddValue(conversation.Id);
                update.AddValue(seq);
                update.AddValue(at);
                update.AddValue(false);
                update.AddValue(now);
                update.AddValue(false);
                update.AddValue(messageId);
                update.AddValue(null);
                _ = await append.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ApplyInboundResult(true, conversation.Id, seq, messageId, InboundPlacement.Appended);
        }
    }

    private static ApplyInboundResult NothingApplied { get; } = new(false, Guid.Empty, 0, Guid.Empty, InboundPlacement.Appended);

    // Whether the request is one a card already stands for: the same control or time, or, when the event has neither,
    // one that is too close to the last card to be another request.
    private static async Task<bool> IsRepeatedRequestAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        InboundFriendEventInput input,
        OpenCard? open,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (input.ControlId is not null || input.ProviderAt is not null)
        {
            using NpgsqlCommand same = new(FriendInviteInboundSql.FindSame, session.Connection, session.Transaction);
            same.AddValue(organizationId.Value);
            same.AddValue(conversationId);
            _ = same.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)input.ControlId ?? DBNull.Value });
            _ = same.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)input.ProviderAt?.ToUniversalTime() ?? DBNull.Value });
            return await same.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
        }

        if (open is { } card)
        {
            return now - card.RequestedAt < ChannelFriendInvitePolicy.RepeatWindow;
        }

        ChannelFriendInviteState state;
        DateTimeOffset closedAt;
        using (NpgsqlCommand latest = new(FriendInviteInboundSql.FindLatestClosed, session.Connection, session.Transaction))
        {
            latest.AddValue(organizationId.Value);
            latest.AddValue(conversationId);
            NpgsqlDataReader reader = await latest.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return false;
                }

                state = (ChannelFriendInviteState)(byte)reader.GetInt16(0);
                closedAt = await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false);
            }
        }

        if (state != ChannelFriendInviteState.Accepted)
        {
            return now - closedAt <= ChannelFriendInvitePolicy.RepeatWindow;
        }

        using NpgsqlCommand mark = new(FriendInviteInboundSql.IsStranger, session.Connection, session.Transaction);
        mark.AddValue(organizationId.Value);
        mark.AddValue(conversationId);
        return await mark.ExecuteScalarAsync(ct).ConfigureAwait(false) is not true;
    }

    private static async Task<OpenCard?> FindOpenCardAsync(OrganizationDbSession session, OrganizationId organizationId, Guid conversationId, CancellationToken ct)
    {
        using NpgsqlCommand find = new(FriendInviteInboundSql.FindOpen, session.Connection, session.Transaction);
        find.AddValue(organizationId.Value);
        find.AddValue(conversationId);
        NpgsqlDataReader reader = await find.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? new OpenCard(reader.GetInt64(0), await reader.GetFieldValueAsync<DateTimeOffset>(3, ct).ConfigureAwait(false))
                : null;
        }
    }

    private static async Task CloseCardAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        long seq,
        ChannelFriendInviteState state,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using NpgsqlCommand close = new(FriendInviteInboundSql.Close, session.Connection, session.Transaction);
        close.AddValue(organizationId.Value);
        close.AddValue(conversationId);
        close.AddValue(seq);
        close.AddValue((short)state);
        close.AddValue(now);
        _ = await close.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<bool> SetStrangerAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        bool stranger,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using NpgsqlCommand mark = new(FriendInviteInboundSql.SetStranger, session.Connection, session.Transaction);
        mark.AddValue(organizationId.Value);
        mark.AddValue(conversationId);
        mark.AddValue(stranger);
        mark.AddValue(now);
        return await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
    }

    private static async Task<bool> HoldsOnlyCardsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        long seq,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(InboundMessageSql.HoldsOnlyCards, session.Connection, session.Transaction);
        cmd.AddValue(organizationId.Value);
        cmd.AddValue(conversationId);
        cmd.AddValue(seq);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
    }

    private static Task<LockedConversation?> LockConversationAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        InboundFriendEventInput input,
        CancellationToken ct)
        => LockConversationAsync(session, organizationId, input.ChannelAccountId, input.ProviderThreadId, ct);

    private readonly record struct OpenCard(long Seq, DateTimeOffset RequestedAt);
}
