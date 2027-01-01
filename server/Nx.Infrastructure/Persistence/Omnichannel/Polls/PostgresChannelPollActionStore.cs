// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Polls;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;

namespace Nx.Infrastructure.Persistence.Omnichannel.Polls;

/// <summary>PostgreSQL implementation of <see cref="IChannelPollActionStore"/>.</summary>
public sealed class PostgresChannelPollActionStore : IChannelPollActionStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChannelPollActionStore"/>.</summary>
    public PostgresChannelPollActionStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<ChannelPollReservation> ReserveAsync(
        ChannelPollActionRecord row,
        ConnectorCommandRecord command,
        AuditLogEntry audit,
        int? expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, row.OrganizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid organization = row.OrganizationId.Value;
            using (NpgsqlCommand hold = Command(session, ChannelPollActionSql.AccountLock, organization, row.ChannelAccountId))
            {
                NpgsqlDataReader held = await hold.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (held.ConfigureAwait(false))
                {
                    if (!await held.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return new ChannelPollReservation(ChannelPollReservationOutcome.NotFound);
                    }
                }
            }

            using (NpgsqlCommand stored = Command(session, ChannelPollActionSql.GetByClientRequest, organization, row.RequestedByMemberId.Value, row.ClientRequestId))
            {
                if (await ReadOneAsync(stored, ct).ConfigureAwait(false) is not null)
                {
                    return new ChannelPollReservation(ChannelPollReservationOutcome.Duplicate);
                }
            }

            if (row.PollSeq is { } seq)
            {
                using NpgsqlCommand poll = Command(session, ChannelPollActionSql.PollVersion, organization, row.ConversationId, seq);
                if (await poll.ExecuteScalarAsync(ct).ConfigureAwait(false) is not int version)
                {
                    return new ChannelPollReservation(ChannelPollReservationOutcome.NotFound);
                }

                if (expectedVersion is { } expected && expected != version)
                {
                    return new ChannelPollReservation(ChannelPollReservationOutcome.Stale);
                }
            }

            using (NpgsqlCommand pending = row.PollSeq is { } of
                ? Command(session, ChannelPollActionSql.PendingForPoll, organization, row.ConversationId, of)
                : Command(session, ChannelPollActionSql.PendingCreate, organization, row.ConversationId))
            {
                if (await pending.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null)
                {
                    return new ChannelPollReservation(ChannelPollReservationOutcome.Busy);
                }
            }

            List<ChannelPollActionHistory> recent = [];
            using (NpgsqlCommand history = Command(session, ChannelPollActionSql.Recent, organization, row.ChannelAccountId, row.CreatedAt - ChannelPollActionPolicy.Window))
            {
                NpgsqlDataReader reader = await history.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        recent.Add(new ChannelPollActionHistory(
                            (ChannelPollActionKind)(byte)reader.GetInt16(0),
                            (ChannelPollActionStatus)(byte)reader.GetInt16(1),
                            reader.GetGuid(2),
                            await reader.GetFieldValueAsync<DateTimeOffset>(3, ct).ConfigureAwait(false),
                            await reader.GetFieldValueAsync<DateTimeOffset>(4, ct).ConfigureAwait(false)));
                    }
                }
            }

            if (ChannelPollActionPolicy.Refusal(recent, row.Kind, row.ConversationId, row.CreatedAt) is { } refusal)
            {
                return new ChannelPollReservation(ChannelPollReservationOutcome.Limited, Refusal: refusal);
            }

            try
            {
                using NpgsqlCommand insert = Command(
                    session,
                    ChannelPollActionSql.Insert,
                    organization,
                    row.Id,
                    row.ChannelAccountId,
                    row.ConversationId,
                    row.PollSeq,
                    row.ClientRequestId,
                    (short)row.Kind,
                    (short)row.Status,
                    row.RequestedByMemberId.Value,
                    row.CreatedAt.ToUniversalTime());
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                return new ChannelPollReservation(ChannelPollReservationOutcome.NotFound);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return new ChannelPollReservation(ChannelPollReservationOutcome.Busy);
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
                row.CreatedAt.ToUniversalTime(),
                command.ExpiresAt.ToUniversalTime()))
            {
                _ = await queue.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await AuditLogWriter.InsertAuditLogAsync(session, row.OrganizationId, audit, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ChannelPollReservation(ChannelPollReservationOutcome.Reserved);
        }
    }

    /// <inheritdoc />
    public Task<ChannelPollActionRecord?> GetByClientRequestAsync(OrganizationId organizationId, MemberId memberId, Guid clientRequestId, CancellationToken ct = default)
        => this.FindAsync(organizationId, ChannelPollActionSql.GetByClientRequest, ct, organizationId.Value, memberId.Value, clientRequestId);

    /// <inheritdoc />
    public Task<ChannelPollActionRecord?> GetAsync(OrganizationId organizationId, Guid id, CancellationToken ct = default)
        => this.FindAsync(organizationId, ChannelPollActionSql.Get, ct, organizationId.Value, id);

    /// <inheritdoc />
    public async Task<bool> HasUnknownActAsync(OrganizationId organizationId, Guid conversationId, long pollSeq, DateTimeOffset since, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand find = Command(session, ChannelPollActionSql.UnknownSince, organizationId.Value, conversationId, pollSeq, since.ToUniversalTime());
            return await find.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
        }
    }

    /// <inheritdoc />
    public async Task<bool> MarkStartedAsync(OrganizationId organizationId, Guid id, DateTimeOffset now, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand mark = Command(session, ChannelPollActionSql.MarkStarted, organizationId.Value, id, now.ToUniversalTime());
            int changed = await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed > 0;
        }
    }

    /// <inheritdoc />
    public async Task<bool> FinishAsync(
        OrganizationId organizationId,
        Guid id,
        ChannelPollActionStatus status,
        long? providerPollId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            if (providerPollId is not null)
            {
                using NpgsqlCommand hold = Command(session, ChannelPollActionSql.LockConversationOfAction, organizationId.Value, id);
                _ = await hold.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            Guid conversationId = Guid.Empty;
            Guid memberId = Guid.Empty;
            using (NpgsqlCommand finish = Command(session, ChannelPollActionSql.Finish, organizationId.Value, id, (short)status, providerPollId, now.ToUniversalTime()))
            {
                NpgsqlDataReader reader = await finish.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return false;
                    }

                    conversationId = reader.GetGuid(0);
                    memberId = reader.GetGuid(1);
                }
            }

            if (providerPollId is { } pollId)
            {
                using NpgsqlCommand name = Command(session, ChannelPollActionSql.NameCreator, organizationId.Value, conversationId, pollId, memberId);
                _ = await name.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<int> ExpireAsync(OrganizationId organizationId, Guid? id, DateTimeOffset createdBefore, DateTimeOffset now, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            List<Guid> ended = [];
            using (NpgsqlCommand expire = new(ChannelPollActionSql.Expire, session.Connection, session.Transaction))
            {
                _ = expire.Parameters.AddWithValue(organizationId.Value);
                _ = expire.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = (object?)id ?? DBNull.Value });
                _ = expire.Parameters.AddWithValue(createdBefore.ToUniversalTime());
                _ = expire.Parameters.AddWithValue(now.ToUniversalTime());
                NpgsqlDataReader reader = await expire.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        ended.Add(reader.GetGuid(0));
                    }
                }
            }

            if (ended.Count > 0)
            {
                using NpgsqlCommand commands = Command(session, ChannelPollActionSql.ExpireCommands, organizationId.Value, ended.ToArray(), now.ToUniversalTime());
                _ = await commands.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return ended.Count;
        }
    }

    private async Task<ChannelPollActionRecord?> FindAsync(OrganizationId organizationId, string sql, CancellationToken ct, params object?[] values)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = Command(session, sql, values);
            return await ReadOneAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    private static async Task<ChannelPollActionRecord?> ReadOneAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            return new ChannelPollActionRecord
            {
                OrganizationId = new OrganizationId(reader.GetGuid(0)),
                Id = reader.GetGuid(1),
                ChannelAccountId = reader.GetGuid(2),
                ConversationId = reader.GetGuid(3),
                PollSeq = await reader.IsDBNullAsync(4, ct).ConfigureAwait(false) ? null : reader.GetInt64(4),
                ClientRequestId = reader.GetGuid(5),
                Kind = (ChannelPollActionKind)(byte)reader.GetInt16(6),
                Status = (ChannelPollActionStatus)(byte)reader.GetInt16(7),
                RequestedByMemberId = new MemberId(reader.GetGuid(8)),
                StartedAt = await reader.ReadNullableDateTimeOffsetAsync(9, ct).ConfigureAwait(false),
                CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
            };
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
}
