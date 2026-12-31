// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbox;

/// <summary>PostgreSQL implementation of <see cref="IInboxFilterStore"/>.</summary>
public sealed class PostgresInboxFilterStore : IInboxFilterStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresInboxFilterStore"/>.</summary>
    public PostgresInboxFilterStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<InboxPage> ListAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        InboxFilter filter,
        InboxCursor? after,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand command = session.CreateFirstCommand(filter.NotAnswered ? InboxFilterSql.ListWaiting : InboxFilterSql.ListNewest);
            Add(command, organizationId.Value);
            Add(command, memberId.Value);
            Add(command, applyVisibility);
            // One more than the page says whether another one follows.
            Add(command, limit + 1);
            Add(command, filter.Unread);
            Add(command, filter.HasPhone);
            Add(command, filter.AssigneeMemberId);
            Add(command, filter.Unassigned);
            Add(command, ArrayOrNull(filter.TagIds));
            Add(command, ArrayOrNull(filter.ChannelAccountIds));
            Add(command, filter.LastMessageFrom?.ToUniversalTime());
            Add(command, filter.LastMessageTo?.ToUniversalTime());
            Add(command, filter.StageId);
            if (filter.NotAnswered)
            {
                // MinValue and MaxValue travel as -infinity and infinity.
                Add(command, after?.At?.ToUniversalTime() ?? DateTimeOffset.MinValue);
                Add(command, after?.ConversationId ?? Guid.Empty);
            }
            else
            {
                bool undated = after is { At: null };
                Add(command, after?.At?.ToUniversalTime() ?? DateTimeOffset.MaxValue);
                Add(command, after?.ConversationId ?? Guid.Empty);
                Add(command, undated);
                Add(command, undated ? after!.ConversationId : Guid.Empty);
            }

            List<ConversationSummary> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadSummaryAsync(reader, ct).ConfigureAwait(false));
                }
            }

            if (rows.Count <= limit)
            {
                return new InboxPage(rows, null);
            }

            rows.RemoveAt(limit);
            ConversationRecord last = rows[^1].Conversation;
            return new InboxPage(rows, new InboxCursor(filter.NotAnswered ? last.WaitingSince : last.LastMessageAt, last.Id));
        }
    }

    /// <inheritdoc />
    public async Task<InboxCounts> CountAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        IReadOnlyList<Guid> channelAccountIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(channelAccountIds);

        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand command = session.CreateFirstCommand(InboxFilterSql.Count);
            Add(command, organizationId.Value);
            Add(command, memberId.Value);
            Add(command, applyVisibility);
            Add(command, ArrayOrNull(channelAccountIds));

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                _ = await reader.ReadAsync(ct).ConfigureAwait(false);
                return new InboxCounts(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
            }
        }
    }

    private static Guid[]? ArrayOrNull(IReadOnlyList<Guid> ids)
        => ids.Count == 0 ? null : [.. ids];

    private static void Add(NpgsqlBatchCommand command, object? value)
        => _ = command.Parameters.AddWithValue(value ?? DBNull.Value);
}
