// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>
/// PostgreSQL implementation of <see cref="IChannelMessageStateStore"/> for recall (customer undo) and reaction state of stored messages, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresChannelMessageStateStore : IChannelMessageStateStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChannelMessageStateStore"/>.</summary>
    public PostgresChannelMessageStateStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public Task<bool> SetReactionAsync(
        OrganizationId organizationId,
        Guid messageId,
        Reaction reaction,
        bool byCustomer,
        CancellationToken ct = default)
        => OmnichannelSessionQueries.ExecuteFlagAsync(
            _dataSource,
            ChannelMessageStateSql.SetReaction,
            organizationId,
            ct,
            messageId,
            (short)reaction,
            byCustomer);

    /// <inheritdoc />
    public async Task<RecallByProviderIdResult> SetReactionByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        Reaction reaction,
        bool byCustomer,
        CancellationToken ct = default)
    {
        if (await OmnichannelSessionQueries.ExecuteFlagAsync(
                _dataSource,
                ChannelMessageStateSql.SetReactionByProviderId,
                organizationId,
                ct,
                channelAccountId,
                providerThreadId,
                providerMessageId,
                (short)reaction,
                byCustomer).ConfigureAwait(false))
        {
            return RecallByProviderIdResult.Marked;
        }

        bool exists = await OmnichannelSessionQueries.ExecuteFlagAsync(
            _dataSource,
            ChannelMessageStateSql.FindMessageByProviderId,
            organizationId,
            ct,
            channelAccountId,
            providerThreadId,
            providerMessageId).ConfigureAwait(false);
        return exists ? RecallByProviderIdResult.AlreadyRecalled : RecallByProviderIdResult.NotFound;
    }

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
            ChannelMessageStateSql.MarkRecalledByProviderId,
            organizationId,
            ct,
            channelAccountId,
            providerThreadId,
            providerMessageId,
            at.ToUniversalTime());

    /// <inheritdoc />
    public async Task<RecallByProviderIdResult> RecallByProviderIdAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        string providerMessageId,
        DateTimeOffset at,
        CancellationToken ct = default)
    {
        if (await this.MarkRecalledByProviderIdAsync(organizationId, channelAccountId, providerThreadId, providerMessageId, at, ct).ConfigureAwait(false))
        {
            return RecallByProviderIdResult.Marked;
        }

        bool recalled = await OmnichannelSessionQueries.ExecuteFlagAsync(
            _dataSource,
            ChannelMessageStateSql.FindRecalledByProviderId,
            organizationId,
            ct,
            channelAccountId,
            providerThreadId,
            providerMessageId).ConfigureAwait(false);
        return recalled ? RecallByProviderIdResult.AlreadyRecalled : RecallByProviderIdResult.NotFound;
    }
}
