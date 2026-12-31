// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Contacts;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat.Contacts;

/// <summary>
/// PostgreSQL implementation of <see cref="IDirectMessagePolicyStore"/>.
/// </summary>
public sealed class PostgresDirectMessagePolicyStore : IDirectMessagePolicyStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDirectMessagePolicyStore"/>.</summary>
    public PostgresDirectMessagePolicyStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<bool> GetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(DirectMessagePolicySql.GetAllowStrangerMessages);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);

            object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            return scalar is bool allowed && allowed;
        }
    }

    /// <inheritdoc />
    public async Task SetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool allowStrangerMessages,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(DirectMessagePolicySql.SetAllowStrangerMessages);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue(allowStrangerMessages);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }
}
