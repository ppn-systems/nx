// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IMessageStateStore"/> for recall and reaction state of stored messages, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresMessageStateStore : IMessageStateStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMessageStateStore"/>.</summary>
    public PostgresMessageStateStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public Task<bool> MarkRecalledAsync(OrganizationId organizationId, Guid messageId, DateTimeOffset at, CancellationToken ct = default)
        => OmnichannelSessionQueries.ExecuteFlagAsync(
            _dataSource,
            OmnichannelSql.MarkRecalled,
            organizationId,
            ct,
            messageId,
            at.ToUniversalTime());

    /// <inheritdoc />
    public Task<bool> SetReactionAsync(
        OrganizationId organizationId,
        Guid messageId,
        Reaction reaction,
        bool byCustomer,
        CancellationToken ct = default)
        => OmnichannelSessionQueries.ExecuteFlagAsync(
            _dataSource,
            OmnichannelSql.SetReaction,
            organizationId,
            ct,
            messageId,
            (short)reaction,
            byCustomer);

    /// <inheritdoc />
    public Task<bool> MarkRecalledByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        DateTimeOffset at,
        CancellationToken ct = default)
        => OmnichannelSessionQueries.ExecuteFlagAsync(
            _dataSource,
            OmnichannelSql.MarkRecalledByProviderId,
            organizationId,
            ct,
            channelAccountId,
            providerThreadId,
            providerMessageId,
            at.ToUniversalTime());

    /// <inheritdoc />
    public Task<bool> SetReactionByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        Reaction reaction,
        CancellationToken ct = default)
        => OmnichannelSessionQueries.ExecuteFlagAsync(
            _dataSource,
            OmnichannelSql.SetCustomerReactionByProviderId,
            organizationId,
            ct,
            channelAccountId,
            providerThreadId,
            providerMessageId,
            (short)reaction);
}
