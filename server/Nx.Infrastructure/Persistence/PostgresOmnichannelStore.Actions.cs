// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Infrastructure.Persistence;

public sealed partial class PostgresOmnichannelStore
{
    /// <inheritdoc />
    public async Task<EnqueueActionResult?> EnqueueRecallAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        MemberId requestedByMemberId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            if (!await MessageInConversationAsync(session, organizationId, conversationId, messageId, ct).ConfigureAwait(false))
            {
                return null;
            }

            Guid jobId = Guid.CreateVersion7();
            object? inserted;
            using (NpgsqlCommand cmd = new(OmnichannelSql.InsertRecallJob, session.Connection, session.Transaction))
            {
                Add(cmd, organizationId.Value);
                Add(cmd, conversationId);
                Add(cmd, jobId);
                Add(cmd, now.ToUniversalTime());
                Add(cmd, requestedByMemberId.Value);
                Add(cmd, messageId);
                inserted = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return inserted is Guid ? new EnqueueActionResult(true, jobId) : new EnqueueActionResult(false, Guid.Empty);
        }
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid jobId = Guid.CreateVersion7();
            object? inserted;
            using (NpgsqlCommand cmd = new(OmnichannelSql.InsertReactionJob, session.Connection, session.Transaction))
            {
                Add(cmd, organizationId.Value);
                Add(cmd, conversationId);
                Add(cmd, jobId);
                Add(cmd, now.ToUniversalTime());
                Add(cmd, requestedByMemberId.Value);
                Add(cmd, messageId);
                Add(cmd, (short)reaction);
                inserted = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return inserted is Guid ? new EnqueueActionResult(true, jobId) : null;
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
    public async Task<ActionDispatch?> GetActionDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetActionDispatch, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, jobId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
        => _ = await this.ExecuteFlagAsync(OmnichannelSql.CompleteActionJob, organizationId, ct, jobId).ConfigureAwait(false);

    /// <inheritdoc />
    public Task<bool> MarkRecalledAsync(OrganizationId organizationId, Guid messageId, DateTimeOffset at, CancellationToken ct = default)
        => this.ExecuteFlagAsync(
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
        => this.ExecuteFlagAsync(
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
        => this.ExecuteFlagAsync(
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
        => this.ExecuteFlagAsync(
            OmnichannelSql.SetCustomerReactionByProviderId,
            organizationId,
            ct,
            channelAccountId,
            providerThreadId,
            providerMessageId,
            (short)reaction);

    /// <inheritdoc />
    public async Task<string?> GetLatestInboundProviderMessageIdAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterSeq,
        long upToSeq,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetLatestInboundProviderMessageId, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, conversationId);
            Add(cmd, afterSeq);
            Add(cmd, upToSeq);
            return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
        }
    }

    private static async Task<bool> MessageInConversationAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(
            "SELECT 1 FROM omni_message WHERE organization_id = $1 AND conversation_id = $2 AND id = $3",
            session.Connection,
            session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, conversationId);
        Add(cmd, messageId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    // Runs a single-statement update whose first parameter is the organization; the remaining values follow in order.
    private async Task<bool> ExecuteFlagAsync(string sql, OrganizationId organizationId, CancellationToken ct, params object[] values)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            foreach (object value in values)
            {
                Add(cmd, value);
            }

            bool changed = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }
}
