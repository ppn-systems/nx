// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Infrastructure.Persistence.Omnichannel.Polls;

/// <summary>PostgreSQL implementation of <see cref="IChannelPollStore"/>.</summary>
public sealed class PostgresChannelPollStore : IChannelPollStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChannelPollStore"/>.</summary>
    public PostgresChannelPollStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<bool> ApplySnapshotAsync(OrganizationId organizationId, Guid conversationId, long seq, ChannelPollSnapshot snapshot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand apply = new(ChannelPollSql.ApplySnapshot, session.Connection, session.Transaction);
            Add(apply, organizationId.Value);
            Add(apply, conversationId);
            Add(apply, seq);
            Add(apply, snapshot.ProviderPollId);
            Add(apply, snapshot.OptionIds.ToArray());
            Add(apply, snapshot.OptionTexts.ToArray());
            Add(apply, snapshot.OptionCounts.ToArray());
            Add(apply, snapshot.OptionChosen.ToArray());
            Add(apply, snapshot.OptionsCut);
            Add(apply, snapshot.IsMultiple);
            Add(apply, snapshot.IsAnonymous);
            Add(apply, snapshot.IsResultHidden);
            Add(apply, snapshot.IsOwn);
            Add(apply, snapshot.IsClosed);
            Add(apply, snapshot.ClosesAt?.ToUniversalTime());
            Add(apply, snapshot.ReadStartedAt.ToUniversalTime());
            _ = apply.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = (object?)snapshot.VotedByMemberId ?? DBNull.Value });
            bool stored = await apply.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return stored;
        }
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
