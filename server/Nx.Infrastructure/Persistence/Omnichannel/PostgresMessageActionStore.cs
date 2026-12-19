// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IMessageActionStore"/> for queued reaction actions, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresMessageActionStore : IMessageActionStore
{
    // Still named by tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs (undeclared path); removal is tracked in https://github.com/ppn-systems/nx/issues/274.
    internal const string MessageInConversationSql = "SELECT 1 FROM omni_message WHERE organization_id = $1 AND conversation_id = $2 AND id = $3";

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMessageActionStore"/>.</summary>
    public PostgresMessageActionStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<EnqueueActionResult?> EnqueueReactionAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        MemberId requestedByMemberId,
        Reaction reaction,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid jobId = Guid.CreateVersion7();
            object? inserted;
            NpgsqlBatchCommand first = session.CreateFirstCommand(OmnichannelSql.InsertReactionJob);
            Add(first, organizationId.Value);
            Add(first, conversationId);
            Add(first, jobId);
            Add(first, now.ToUniversalTime());
            Add(first, requestedByMemberId.Value);
            Add(first, messageId);
            Add(first, (short)reaction);
            inserted = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);

            await session.CommitAsync(ct).ConfigureAwait(false);
            return inserted is Guid ? new EnqueueActionResult(true, jobId) : null;
        }
    }

    /// <inheritdoc />
    public async Task<ActionDispatch?> GetActionDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OmnichannelSql.GetActionDispatch);
            Add(first, organizationId.Value);
            Add(first, jobId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return new ActionDispatch(
                    reader.GetGuid(0),
                    (OutboundJobKind)reader.GetInt16(1),
                    reader.GetGuid(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    (Reaction)(byte)reader.GetInt16(6));
            }
        }
    }

    /// <inheritdoc />
    public async Task CompleteActionJobAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
        => _ = await OmnichannelSessionQueries.ExecuteFlagAsync(_dataSource, OmnichannelSql.CompleteActionJob, organizationId, ct, jobId).ConfigureAwait(false);

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
