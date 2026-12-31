// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Infrastructure.Persistence.Omnichannel.Conversations;

/// <summary>
/// PostgreSQL implementation of <see cref="IConversationMarkerPullStore"/>: the connector side of the provider marker pull. The
/// local states are read in keyset pages inside one transaction, whose start is the read time; every write is one guarded statement
/// that announces the change with an ids-only notification, so a local intent recorded after the read is never overwritten.
/// </summary>
public sealed class PostgresConversationMarkerPullStore : IConversationMarkerPullStore
{
    private const int DefaultPageSize = 1000;

    private readonly NpgsqlDataSource _dataSource;
    private readonly int _pageSize;
    private readonly Func<CancellationToken, Task>? _pageRead;

    /// <summary>Initializes a new <see cref="PostgresConversationMarkerPullStore"/>.</summary>
    public PostgresConversationMarkerPullStore(NpgsqlDataSource dataSource)
        : this(dataSource, DefaultPageSize, pageRead: null)
    {
    }

    // For tests: a small page, and a call after each page so that a test can write between two pages.
    internal PostgresConversationMarkerPullStore(NpgsqlDataSource dataSource, int pageSize, Func<CancellationToken, Task>? pageRead)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        _dataSource = dataSource;
        _pageSize = pageSize;
        _pageRead = pageRead;
    }

    /// <inheritdoc />
    public async Task<ConversationMarkerLocalSnapshot> ReadMarkerStatesAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset readAt = default;
            List<ConversationMarkerLocalState> states = [];

            // The erasure rewrites the thread id of a conversation, which can bring it back in a later page.
            HashSet<Guid> seen = [];
            string after = string.Empty;
            int rows;
            do
            {
                rows = 0;
                using NpgsqlCommand cmd = new(ConversationMarkerPullSql.ReadStates, session.Connection, session.Transaction);
                Add(cmd, organizationId.Value);
                Add(cmd, channelAccountId);
                Add(cmd, _pageSize);
                Add(cmd, after);
                Add(cmd, (short)ConversationMarkerKind.Pin);
                Add(cmd, (short)ConversationMarkerKind.Mute);
                Add(cmd, (short)ConversationMarkerKind.ManualUnread);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        readAt = await reader.GetFieldValueAsync<DateTimeOffset>(0, ct).ConfigureAwait(false);
                        if (await reader.IsDBNullAsync(1, ct).ConfigureAwait(false))
                        {
                            continue;
                        }

                        rows++;
                        Guid conversationId = reader.GetGuid(1);
                        after = reader.GetString(2);
                        if (!seen.Add(conversationId))
                        {
                            continue;
                        }

                        bool hasMarker = !await reader.IsDBNullAsync(4, ct).ConfigureAwait(false);
                        states.Add(new ConversationMarkerLocalState
                        {
                            ConversationId = conversationId,
                            ProviderThreadId = after,
                            ConversationKind = (ChannelConversationKind)(byte)reader.GetInt16(3),
                            Pinned = hasMarker && reader.GetBoolean(4),
                            MutedUntil = await reader.IsDBNullAsync(5, ct).ConfigureAwait(false)
                                ? null
                                : await reader.GetFieldValueAsync<DateTimeOffset>(5, ct).ConfigureAwait(false),
                            ManualUnread = hasMarker && reader.GetBoolean(6),
                            UpdatedAt = await reader.IsDBNullAsync(7, ct).ConfigureAwait(false)
                                ? null
                                : await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false),
                            PinPending = reader.GetBoolean(8),
                            MutePending = reader.GetBoolean(9),
                            ManualUnreadPending = reader.GetBoolean(10),
                        });
                    }
                }

                if (_pageRead is not null)
                {
                    await _pageRead(ct).ConfigureAwait(false);
                }
            }
            while (rows == _pageSize);

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ConversationMarkerLocalSnapshot(readAt, states);
        }
    }

    /// <inheritdoc />
    public async Task<int> ApplyPulledMarkersAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        IReadOnlyList<ConversationMarkerPulledChange> changes,
        DateTimeOffset readAt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0)
        {
            return 0;
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            int changed = 0;
            foreach (ConversationMarkerPulledChange pulled in changes)
            {
                ConversationMarkerChange change = pulled.Change;
                DateTimeOffset? until = change.Kind == ConversationMarkerKind.Mute && change.Enabled
                    ? change.MuteUntil?.ToUniversalTime()
                    : null;

                using NpgsqlCommand cmd = new(ConversationMarkerPullSql.ApplyPulled, session.Connection, session.Transaction);
                Add(cmd, organizationId.Value);
                Add(cmd, pulled.ConversationId);
                Add(cmd, channelAccountId);
                Add(cmd, (short)change.Kind);
                Add(cmd, change.Kind != ConversationMarkerKind.Mute && change.Enabled);
                Add(cmd, until);
                Add(cmd, readAt.ToUniversalTime());
                Add(cmd, (short)ConversationMarkerKind.Pin);
                Add(cmd, (short)ConversationMarkerKind.Mute);
                Add(cmd, (short)ConversationMarkerKind.ManualUnread);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        changed++;
                    }
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
