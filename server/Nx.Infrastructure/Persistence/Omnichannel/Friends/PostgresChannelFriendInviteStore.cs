// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;

namespace Nx.Infrastructure.Persistence.Omnichannel.Friends;

/// <summary>PostgreSQL implementation of <see cref="IChannelFriendInviteStore"/>.</summary>
public sealed class PostgresChannelFriendInviteStore : IChannelFriendInviteStore
{
    // A write that lost a deadlock is made again; the provider call is not.
    private const int MaxRecordAttempts = 3;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChannelFriendInviteStore"/>.</summary>
    public PostgresChannelFriendInviteStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<ChannelFriendAnswerReservation> ReserveAsync(
        ChannelFriendRequestRecord row,
        ConnectorCommandRecord command,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(audit);
        if (row.Kind is not (ChannelFriendRequestKind.Accept or ChannelFriendRequestKind.Decline)
            || row.ConversationId is not { } conversationId || row.Seq is not { } seq)
        {
            throw new ArgumentException("An answer names its card and is an accept or a decline.", nameof(row));
        }

        DateTimeOffset now = row.CreatedAt.ToUniversalTime();
        DateTimeOffset since = now - ChannelFriendRequestPolicy.Window;
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, row.OrganizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid organization = row.OrganizationId.Value;
            using (NpgsqlCommand conversation = Command(session, FriendInviteAnswerSql.LockConversation, organization, conversationId))
            {
                if (await conversation.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.NotFound);
                }
            }

            using (NpgsqlCommand hold = Command(session, ChannelFriendRequestSql.AccountLock, organization, row.ChannelAccountId))
            {
                NpgsqlDataReader held = await hold.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (held.ConfigureAwait(false))
                {
                    if (!await held.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.NotFound);
                    }
                }
            }

            if (await ReadCardAsync(session, organization, conversationId, seq, ct).ConfigureAwait(false) is not { } card)
            {
                return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.NotFound);
            }

            if (card.State != ChannelFriendInviteState.Waiting)
            {
                return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.Conflict, card);
            }

            using (NpgsqlCommand account = Command(
                session,
                FriendInviteAnswerSql.AccountAnswers,
                organization,
                row.ChannelAccountId,
                (short)ChannelFriendRequestStatus.Pending,
                since))
            {
                NpgsqlDataReader reader = await account.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    _ = await reader.ReadAsync(ct).ConfigureAwait(false);
                    long pending = reader.GetInt64(0);
                    DateTimeOffset? last = await reader.ReadNullableDateTimeOffsetAsync(1, ct).ConfigureAwait(false);
                    long used = reader.GetInt64(2);
                    if (pending > 0 || (last is { } at && now - at < ChannelFriendInvitePolicy.MinSpacing))
                    {
                        return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.TooSoon, card);
                    }

                    if (used >= ChannelFriendInvitePolicy.DailyCap)
                    {
                        return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.DailyCapReached, card);
                    }
                }
            }

            using (NpgsqlCommand mine = Command(session, FriendInviteAnswerSql.CardAnswers, organization, conversationId, seq, since))
            {
                NpgsqlDataReader reader = await mine.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    _ = await reader.ReadAsync(ct).ConfigureAwait(false);
                    long attempts = reader.GetInt64(0);
                    DateTimeOffset? written = await reader.ReadNullableDateTimeOffsetAsync(1, ct).ConfigureAwait(false);
                    if (attempts >= ChannelFriendInvitePolicy.AttemptsPerCard)
                    {
                        return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.AttemptsUsed, card);
                    }

                    if (card.Note != ChannelFriendInviteNote.None && written is { } at && now - at < ChannelFriendInvitePolicy.RetryWait)
                    {
                        return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.Waiting, card);
                    }
                }
            }

            ChannelFriendInviteState answering = row.Kind == ChannelFriendRequestKind.Accept
                ? ChannelFriendInviteState.Accepting
                : ChannelFriendInviteState.Declining;
            using (NpgsqlCommand set = Command(session, FriendInviteAnswerSql.SetAnswering, organization, conversationId, seq, (short)answering, row.Id))
            {
                _ = await set.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand insert = Command(
                session,
                FriendInviteAnswerSql.InsertAnswer,
                organization,
                row.Id,
                row.ChannelAccountId,
                (short)row.Kind,
                (short)ChannelFriendRequestStatus.Pending,
                row.RequestedByMemberId.Value,
                now,
                conversationId,
                seq))
            {
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand queue = Command(
                session,
                ConnectorCommandSql.InsertConnectorCommand,
                organization,
                command.Id,
                (short)command.ChannelKind,
                command.ChannelAccountId,
                (short)command.Kind,
                (short)command.State,
                command.RequestedByMemberId.Value,
                command.PayloadJson,
                now,
                command.ExpiresAt.ToUniversalTime()))
            {
                _ = await queue.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditLogWriter.InsertAuditLogAsync(session, row.OrganizationId, audit, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ChannelFriendAnswerReservation(
                ChannelFriendAnswerReservationOutcome.Done,
                card with { State = answering, Note = ChannelFriendInviteNote.None, AnswerRequestId = row.Id });
        }
    }

    /// <inheritdoc />
    public async Task<ChannelFriendAnswerReservation> DismissAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long seq,
        AuditLogEntry audit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid organization = organizationId.Value;
            using (NpgsqlCommand conversation = Command(session, FriendInviteAnswerSql.LockConversation, organization, conversationId))
            {
                _ = await conversation.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            if (await ReadCardAsync(session, organization, conversationId, seq, ct).ConfigureAwait(false) is not { } card)
            {
                return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.NotFound);
            }

            if (!ChannelFriendInvitePolicy.CanDismiss(card))
            {
                return new ChannelFriendAnswerReservation(ChannelFriendAnswerReservationOutcome.Conflict, card);
            }

            DateTimeOffset now = nowUtc.ToUniversalTime();
            using (NpgsqlCommand close = Command(
                session,
                FriendInviteAnswerSql.CloseCard,
                organization,
                conversationId,
                seq,
                (short)ChannelFriendInviteState.NoLongerOpen,
                now))
            {
                _ = await close.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ChannelFriendAnswerReservation(
                ChannelFriendAnswerReservationOutcome.Done,
                card with { State = ChannelFriendInviteState.NoLongerOpen, Note = ChannelFriendInviteNote.None, ClosedAt = now });
        }
    }

    /// <inheritdoc />
    public async Task<ChannelFriendAnswerStart> MarkStartedAsync(OrganizationId organizationId, Guid requestId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand mark = Command(session, FriendInviteAnswerSql.MarkStarted, organizationId.Value, requestId, nowUtc.ToUniversalTime());
            if (await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0)
            {
                await session.CommitAsync(ct).ConfigureAwait(false);
                return ChannelFriendAnswerStart.Marked;
            }

            using NpgsqlCommand before = Command(session, FriendInviteAnswerSql.WasStarted, organizationId.Value, requestId);
            return await before.ExecuteScalarAsync(ct).ConfigureAwait(false) is null
                ? ChannelFriendAnswerStart.Superseded
                : ChannelFriendAnswerStart.AlreadyStarted;
        }
    }

    /// <inheritdoc />
    public async Task RecordAsync(
        OrganizationId organizationId,
        Guid requestId,
        ChannelFriendAnswerOutcome outcome,
        string? errorCode,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await this.TryRecordAsync(organizationId, requestId, outcome, errorCode, nowUtc.ToUniversalTime(), ct).ConfigureAwait(false);
                return;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected && attempt < MaxRecordAttempts)
            {
                // The transaction was rolled back whole; write it again.
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> HasOpenCardAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand find = Command(session, FriendInviteAnswerSql.HasOpenCard, organizationId.Value, channelAccountId, providerUserId);
            return await find.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
        }
    }

    private async Task TryRecordAsync(
        OrganizationId organizationId,
        Guid requestId,
        ChannelFriendAnswerOutcome outcome,
        string? errorCode,
        DateTimeOffset now,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid organization = organizationId.Value;
            if (await ReadAnswerAsync(session, FriendInviteAnswerSql.FindAnswer, organization, requestId, ct).ConfigureAwait(false) is not { } found)
            {
                return;
            }

            using (NpgsqlCommand conversation = Command(session, FriendInviteAnswerSql.LockConversation, organization, found.ConversationId))
            {
                _ = await conversation.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            if (await ReadAnswerAsync(session, FriendInviteAnswerSql.LockAnswer, organization, requestId, ct).ConfigureAwait(false) is not { } answer)
            {
                return;
            }

            bool pending = answer.Status == ChannelFriendRequestStatus.Pending;
            bool expired = answer.ErrorCode == ChannelFriendRequestPolicy.ExpiredErrorCode;
            (ChannelFriendRequestStatus status, ChannelFriendInviteNote note) = outcome switch
            {
                ChannelFriendAnswerOutcome.Succeeded => (ChannelFriendRequestStatus.Sent, ChannelFriendInviteNote.None),
                ChannelFriendAnswerOutcome.Refused => (ChannelFriendRequestStatus.Failed, ChannelFriendInviteNote.Refused),
                ChannelFriendAnswerOutcome.Blocked => (ChannelFriendRequestStatus.Blocked, ChannelFriendInviteNote.Refused),
                ChannelFriendAnswerOutcome.Unknown => (ChannelFriendRequestStatus.Failed, ChannelFriendInviteNote.OutcomeUnknown),
                ChannelFriendAnswerOutcome.NotCalled or _ => (ChannelFriendRequestStatus.Failed, ChannelFriendInviteNote.None),
            };

            // Several refusals in a row that nobody can explain pause the account as a block does.
            if (outcome == ChannelFriendAnswerOutcome.Refused && errorCode == ChannelFriendInvitePolicy.UnexplainedRefusalCode
                && await IsRefusalStreakAsync(session, organization, answer.ChannelAccountId, requestId, ct).ConfigureAwait(false))
            {
                status = ChannelFriendRequestStatus.Blocked;
            }

            if (pending || (expired && outcome is ChannelFriendAnswerOutcome.Succeeded or ChannelFriendAnswerOutcome.Blocked))
            {
                using NpgsqlCommand set = Command(session, FriendInviteAnswerSql.SetAnswerOutcome, organization, requestId, (short)status, errorCode, now);
                _ = await set.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (await ReadCardAsync(session, organization, answer.ConversationId, answer.Seq, ct).ConfigureAwait(false) is { IsOpen: true } card)
            {
                if (outcome == ChannelFriendAnswerOutcome.Succeeded)
                {
                    bool accept = answer.Kind == ChannelFriendRequestKind.Accept;
                    using (NpgsqlCommand close = Command(
                        session,
                        FriendInviteAnswerSql.CloseCard,
                        organization,
                        answer.ConversationId,
                        answer.Seq,
                        (short)(accept ? ChannelFriendInviteState.Accepted : ChannelFriendInviteState.Declined),
                        now))
                    {
                        _ = await close.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    if (accept)
                    {
                        using NpgsqlCommand clear = Command(session, FriendInviteAnswerSql.ClearStranger, organization, answer.ConversationId, now);
                        _ = await clear.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }
                }
                else if (card.State != ChannelFriendInviteState.Waiting && card.AnswerRequestId == requestId)
                {
                    using NpgsqlCommand back = Command(session, FriendInviteAnswerSql.GiveBack, organization, answer.ConversationId, answer.Seq, (short)note);
                    _ = await back.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<bool> IsRefusalStreakAsync(OrganizationDbSession session, Guid organization, Guid accountId, Guid requestId, CancellationToken ct)
    {
        using NpgsqlCommand last = Command(
            session,
            FriendInviteAnswerSql.LastCalledCodes,
            organization,
            accountId,
            requestId,
            ChannelFriendInvitePolicy.RefusalStreak - 1);
        NpgsqlDataReader reader = await last.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            int same = 0;
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                if (await reader.ReadNullableStringAsync(0, ct).ConfigureAwait(false) != ChannelFriendInvitePolicy.UnexplainedRefusalCode)
                {
                    return false;
                }

                same++;
            }

            return same == ChannelFriendInvitePolicy.RefusalStreak - 1;
        }
    }

    private static async Task<ChannelFriendInviteRecord?> ReadCardAsync(
        OrganizationDbSession session,
        Guid organization,
        Guid conversationId,
        long seq,
        CancellationToken ct)
    {
        using NpgsqlCommand find = Command(session, FriendInviteAnswerSql.LockCard, organization, conversationId, seq);
        NpgsqlDataReader reader = await find.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? new ChannelFriendInviteRecord(
                    (ChannelFriendInviteState)(byte)reader.GetInt16(0),
                    (ChannelFriendInviteNote)(byte)reader.GetInt16(1),
                    await reader.GetFieldValueAsync<DateTimeOffset>(2, ct).ConfigureAwait(false),
                    await reader.ReadNullableDateTimeOffsetAsync(3, ct).ConfigureAwait(false),
                    await reader.ReadNullableGuidAsync(4, ct).ConfigureAwait(false))
                : null;
        }
    }

    private static async Task<Answer?> ReadAnswerAsync(OrganizationDbSession session, string sql, Guid organization, Guid requestId, CancellationToken ct)
    {
        using NpgsqlCommand find = Command(session, sql, organization, requestId);
        NpgsqlDataReader reader = await find.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? new Answer(
                    reader.GetGuid(0),
                    reader.GetGuid(1),
                    reader.GetInt64(2),
                    (ChannelFriendRequestKind)(byte)reader.GetInt16(3),
                    (ChannelFriendRequestStatus)(byte)reader.GetInt16(4),
                    await reader.ReadNullableStringAsync(5, ct).ConfigureAwait(false))
                : null;
        }
    }

    private static NpgsqlCommand Command(OrganizationDbSession session, string sql, params object?[] values)
    {
        NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        foreach (object? value in values)
        {
            _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
        }

        return cmd;
    }

    private sealed record Answer(
        Guid ChannelAccountId,
        Guid ConversationId,
        long Seq,
        ChannelFriendRequestKind Kind,
        ChannelFriendRequestStatus Status,
        string? ErrorCode);
}
