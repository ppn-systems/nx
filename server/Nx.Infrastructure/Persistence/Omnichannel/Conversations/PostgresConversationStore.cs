// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;

namespace Nx.Infrastructure.Persistence.Omnichannel.Conversations;

/// <summary>
/// PostgreSQL implementation of <see cref="IConversationStore"/> for omnichannel conversations, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresConversationStore : IConversationStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresConversationStore"/>.</summary>
    public PostgresConversationStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<ConversationRecord?> GetConversationAsync(
        OrganizationId organizationId,
        Guid conversationId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ConversationSql.GetConversation);
            Add(first, organizationId.Value);
            Add(first, conversationId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadConversationAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<RoutedConversation?> GetRoutedConversationAsync(
        OrganizationId organizationId,
        Guid conversationId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ConversationSql.GetRoutedConversation);
            Add(first, organizationId.Value);
            Add(first, conversationId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                ConversationRecord conversation = await OmnichannelDataReaderMapper.ReadConversationAsync(reader, ct).ConfigureAwait(false);
                RoutingSettings fallback = RoutingSettings.CreateDefault(conversation.ChannelAccountId);
                return await reader.IsDBNullAsync(17, ct).ConfigureAwait(false)
                    ? new RoutedConversation(conversation, fallback.Visibility, fallback.Mode, fallback.AutoAssignFirstReplier)
                    : new RoutedConversation(conversation, (VisibilityMode)(byte)reader.GetInt16(17), (RoutingMode)(byte)reader.GetInt16(18), reader.GetBoolean(19));
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationSummary>> ListConversationsForMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        int limit,
        bool applyVisibility = false,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ConversationSql.ListConversationsForMember);
            Add(first, organizationId.Value);
            Add(first, memberId.Value);
            Add(first, limit);
            Add(first, applyVisibility);

            List<ConversationSummary> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadSummaryAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<ConversationSummary?> GetConversationSummaryAsync(
        OrganizationId organizationId,
        MemberId memberId,
        Guid conversationId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // An empty member is a group event: it uses the projection without read state.
            NpgsqlBatchCommand first = session.CreateFirstCommand(memberId.IsEmpty ? InboxQuerySql.GetEventRows : ConversationSql.GetConversationSummary);
            Add(first, organizationId.Value);
            if (memberId.IsEmpty)
            {
                Add(first, (Guid[])[conversationId]);
            }
            else
            {
                Add(first, memberId.Value);
                Add(first, conversationId);
            }

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadSummaryAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<long?> MarkConversationReadAsync(
        OrganizationId organizationId,
        Guid conversationId,
        MemberId memberId,
        long upToSeq,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ConversationSql.MarkConversationRead);
            Add(first, organizationId.Value);
            Add(first, conversationId);
            Add(first, memberId.Value);
            Add(first, upToSeq);

            object? stored = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return stored is long value ? value : null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>?> SetConversationAssigneesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        MemberId actingMemberId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid[] ids = new Guid[assigneeMemberIds.Count];
            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = assigneeMemberIds[i];
            }

            NpgsqlBatchCommand first = session.CreateFirstCommand(ConversationSql.LockConversationAssignees);
            Add(first, organizationId.Value);
            Add(first, conversationId);
            if (await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false) is not Guid[] before)
            {
                return null;
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            using (NpgsqlCommand update = new(ConversationSql.SetConversationAssignees, session.Connection, session.Transaction))
            {
                _ = update.Parameters.AddWithValue(organizationId.Value);
                _ = update.Parameters.AddWithValue(conversationId);
                _ = update.Parameters.AddWithValue(ids);
                _ = update.Parameters.AddWithValue(now);
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await CustomerPushSessionQueries
                .QueueAssignmentAsync(session, organizationId, conversationId, before, ids, actingMemberId.Value, now, ct)
                .ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return before;
        }
    }

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
