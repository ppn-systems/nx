// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IOutboundJobStore"/> for the outbound delivery job queue, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresOutboundJobStore : IOutboundJobStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresOutboundJobStore"/>.</summary>
    public PostgresOutboundJobStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboundJobRecord>> ClaimOutboundJobsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ClaimOutboundJobs, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, channelAccountId);
            Add(cmd, limit);

            List<OutboundJobRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadOutboundJobAsync(reader, ct).ConfigureAwait(false));
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<OutboundDispatch?> GetOutboundDispatchAsync(
        OrganizationId organizationId,
        Guid jobId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetOutboundDispatch, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, jobId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                Guid? attachment = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : reader.GetGuid(6);
                return new OutboundDispatch(
                    reader.GetGuid(0),
                    reader.GetGuid(1),
                    reader.GetGuid(2),
                    reader.GetGuid(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    attachment,
                    await reader.ReadNullableGuidAsync(7, ct).ConfigureAwait(false));
            }
        }
    }

    /// <inheritdoc />
    public async Task<QuoteDispatch?> GetQuoteDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetQuoteDispatch, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, jobId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return new QuoteDispatch(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetInt64(6));
            }
        }
    }

    /// <inheritdoc />
    public async Task CompleteOutboundJobAsync(
        OrganizationId organizationId,
        Guid jobId,
        string providerMessageId,
        string providerCliMessageId = "",
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerMessageId);
        ArgumentNullException.ThrowIfNull(providerCliMessageId);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? messageId;
            using (NpgsqlCommand cmd = new(OmnichannelSql.CompleteOutboundJob, session.Connection, session.Transaction))
            {
                Add(cmd, organizationId.Value);
                Add(cmd, jobId);
                Add(cmd, providerMessageId);
                object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                messageId = scalar is Guid id ? id : null;
            }

            if (messageId is { } message)
            {
                using NpgsqlCommand sent = new(OmnichannelSql.MarkMessageSent, session.Connection, session.Transaction);
                Add(sent, organizationId.Value);
                Add(sent, message);
                Add(sent, providerMessageId);
                Add(sent, providerCliMessageId);
                _ = await sent.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task FailOutboundJobAsync(
        OrganizationId organizationId,
        Guid jobId,
        string errorMessage,
        DateTimeOffset? retryAt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(errorMessage);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? messageId = null;
            bool permanent = false;
            bool isSend = true;
            using (NpgsqlCommand cmd = new(OmnichannelSql.FailOutboundJob, session.Connection, session.Transaction))
            {
                Add(cmd, organizationId.Value);
                Add(cmd, jobId);
                Add(cmd, errorMessage);
                Add(cmd, retryAt?.ToUniversalTime());

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        messageId = reader.GetGuid(0);
                        permanent = (OutboundJobState)reader.GetInt16(1) == OutboundJobState.Failed;
                        isSend = (OutboundJobKind)reader.GetInt16(2) == OutboundJobKind.Send;
                    }
                }
            }

            // A failed recall or reaction never marks the target message as failed.
            if (permanent && isSend && messageId is { } message)
            {
                using NpgsqlCommand failed = new(OmnichannelSql.MarkMessageFailed, session.Connection, session.Transaction);
                Add(failed, organizationId.Value);
                Add(failed, message);
                _ = await failed.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> MarkOutboundSendStartedAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.MarkOutboundSendStarted, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, jobId);
            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task ReleaseUnstartedOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(jobIds);
        if (jobIds.Count == 0)
        {
            return;
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ReleaseUnstartedOutboundJobs, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, jobIds.ToArray());
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<OutboundReclaimResult> ReclaimStaleOutboundJobsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        TimeSpan claimLease,
        TimeSpan sendLease,
        int maxAttempts,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        ArgumentOutOfRangeException.ThrowIfLessThan(claimLease, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(sendLease, TimeSpan.Zero);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            int requeued = 0;
            using (NpgsqlCommand requeue = new(OmnichannelSql.RequeueStaleOutboundJobs, session.Connection, session.Transaction))
            {
                AddReclaimParameters(requeue, organizationId, channelAccountId, claimLease, sendLease, maxAttempts);
                NpgsqlDataReader reader = await requeue.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        requeued++;
                    }
                }
            }

            int failed = 0;
            List<Guid> failedSendMessages = [];
            using (NpgsqlCommand fail = new(OmnichannelSql.FailStaleOutboundJobs, session.Connection, session.Transaction))
            {
                AddReclaimParameters(fail, organizationId, channelAccountId, claimLease, sendLease, maxAttempts);
                NpgsqlDataReader reader = await fail.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        failed++;
                        if ((OutboundJobKind)reader.GetInt16(1) == OutboundJobKind.Send)
                        {
                            failedSendMessages.Add(reader.GetGuid(0));
                        }
                    }
                }
            }

            if (failedSendMessages.Count > 0)
            {
                using NpgsqlCommand messages = new(OmnichannelSql.MarkMessagesFailed, session.Connection, session.Transaction);
                Add(messages, organizationId.Value);
                Add(messages, failedSendMessages.ToArray());
                _ = await messages.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new OutboundReclaimResult(requeued, failed);
        }
    }

    private static void AddReclaimParameters(
        NpgsqlCommand cmd,
        OrganizationId organizationId,
        Guid channelAccountId,
        TimeSpan claimLease,
        TimeSpan sendLease,
        int maxAttempts)
    {
        Add(cmd, organizationId.Value);
        Add(cmd, channelAccountId);
        Add(cmd, claimLease.TotalSeconds);
        Add(cmd, sendLease.TotalSeconds);
        Add(cmd, maxAttempts);
    }
    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
