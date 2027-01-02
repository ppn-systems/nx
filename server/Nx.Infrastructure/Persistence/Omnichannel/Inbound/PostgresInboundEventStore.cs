// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbound;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbound;

/// <summary>
/// PostgreSQL implementation of <see cref="IInboundEventStore"/> for the connector inbound event inbox, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresInboundEventStore : IInboundEventStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresInboundEventStore"/>.</summary>
    public PostgresInboundEventStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<bool> TryEnqueueInboundEventAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerEventKey,
        string payloadJson,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerEventKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboundEventSql.TryEnqueueInboundEvent);
            first.AddValue(organizationId.Value);
            first.AddValue(Guid.CreateVersion7());
            first.AddValue(channelAccountId);
            first.AddValue(providerEventKey);
            first.AddValue(payloadJson);
            first.AddValue(_timeProvider.GetUtcNow());

            int rows = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows == 1;
        }
    }

    /// <inheritdoc />
    public async Task<bool> InboundEventExistsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerEventKey,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerEventKey);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboundEventSql.InboundEventExists);
            first.AddValue(organizationId.Value);
            first.AddValue(channelAccountId);
            first.AddValue(providerEventKey);

            object? exists = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return exists is true;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InboundEventRecord>> ClaimInboundEventsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(InboundEventSql.ClaimInboundEvents, session.Connection, session.Transaction);
            cmd.AddValue(organizationId.Value);
            cmd.AddValue(limit);

            List<InboundEventRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadInboundEventAsync(reader, ct).ConfigureAwait(false));
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }

    /// <inheritdoc />
    public async Task MarkInboundEventProcessedAsync(
        OrganizationId organizationId,
        Guid eventId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboundEventSql.MarkInboundEventProcessed);
            first.AddValue(organizationId.Value);
            first.AddValue(eventId);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<int> RedactProcessedInboundPayloadsAsync(
        OrganizationId organizationId,
        DateTimeOffset processedBefore,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboundEventSql.RedactProcessedInboundEventPayloads);
            first.AddValue(organizationId.Value);
            first.AddValue(processedBefore.ToUniversalTime());
            first.AddValue(limit);
            int redacted = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return redacted;
        }
    }

    /// <inheritdoc />
    public async Task<int> RedactDeadLetteredInboundPayloadsAsync(
        OrganizationId organizationId,
        DateTimeOffset deadLetteredBefore,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboundEventSql.RedactDeadLetteredInboundEventPayloads);
            first.AddValue(organizationId.Value);
            first.AddValue(deadLetteredBefore.ToUniversalTime());
            first.AddValue(limit);
            int redacted = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return redacted;
        }
    }

    /// <inheritdoc />
    public async Task ReleaseInboundEventAsync(
        OrganizationId organizationId,
        Guid eventId,
        string errorCode,
        TimeSpan retryDelay,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentOutOfRangeException.ThrowIfLessThan(retryDelay, TimeSpan.Zero);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboundEventSql.ReleaseInboundEvent);
            first.AddValue(organizationId.Value);
            first.AddValue(eventId);
            first.AddValue(errorCode);
            first.AddValue(retryDelay.TotalSeconds);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task DeadLetterInboundEventAsync(
        OrganizationId organizationId,
        Guid eventId,
        string errorCode,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboundEventSql.DeadLetterInboundEvent);
            first.AddValue(organizationId.Value);
            first.AddValue(eventId);
            first.AddValue(errorCode);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<int> CountDeadLetteredInboundEventsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(InboundEventSql.CountDeadLetteredInboundEvents, session.Connection, session.Transaction);
            cmd.AddValue(organizationId.Value);
            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return Convert.ToInt32(scalar, System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}

/// <summary>
/// PostgreSQL implementation of <see cref="IInboundMediaStore"/>: a connector's claim/complete/release of
/// events awaiting media re-hosting, under transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresInboundMediaStore : IInboundMediaStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresInboundMediaStore"/>.</summary>
    public PostgresInboundMediaStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InboundEventRecord>> ClaimMediaEventsAsync(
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
            using NpgsqlCommand cmd = new(InboundEventSql.ClaimMediaEvents, session.Connection, session.Transaction);
            cmd.AddValue(organizationId.Value);
            cmd.AddValue(channelAccountId);
            cmd.AddValue(limit);

            List<InboundEventRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadInboundEventAsync(reader, ct).ConfigureAwait(false));
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<bool> CompleteMediaAsync(
        OrganizationId organizationId,
        Guid eventId,
        string rewrittenPayloadJson,
        string? errorCode,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rewrittenPayloadJson);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            int rows;
            using (NpgsqlCommand update = new(InboundEventSql.CompleteMedia, session.Connection, session.Transaction))
            {
                update.AddValue(organizationId.Value);
                update.AddValue(eventId);
                update.AddValue(rewrittenPayloadJson);
                update.AddValue(errorCode);
                rows = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (rows > 0)
            {
                // Wake the Host worker at once; an UPDATE does not fire the insert trigger.
                using NpgsqlCommand notify = new(InboundEventSql.NotifyInboundEvent, session.Connection, session.Transaction);
                notify.AddValue(organizationId.Value);
                notify.AddValue(eventId);
                _ = await notify.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows > 0;
        }
    }

    /// <inheritdoc />
    public async Task<bool> ReleaseMediaAsync(
        OrganizationId organizationId,
        Guid eventId,
        string errorCode,
        TimeSpan retryDelay,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentOutOfRangeException.ThrowIfLessThan(retryDelay, TimeSpan.Zero);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(InboundEventSql.ReleaseMedia);
            first.AddValue(organizationId.Value);
            first.AddValue(eventId);
            first.AddValue(errorCode);
            first.AddValue(retryDelay.TotalSeconds);
            int rows = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows > 0;
        }
    }
}
