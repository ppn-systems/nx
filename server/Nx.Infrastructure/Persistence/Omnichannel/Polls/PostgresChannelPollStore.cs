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
            apply.AddValue(organizationId.Value);
            apply.AddValue(conversationId);
            apply.AddValue(seq);
            apply.AddValue(snapshot.ProviderPollId);
            apply.AddValue(snapshot.OptionIds.ToArray());
            apply.AddValue(snapshot.OptionTexts.ToArray());
            apply.AddValue(snapshot.OptionCounts.ToArray());
            apply.AddValue(snapshot.OptionChosen.ToArray());
            apply.AddValue(snapshot.OptionsCut);
            apply.AddValue(snapshot.IsMultiple);
            apply.AddValue(snapshot.IsAnonymous);
            apply.AddValue(snapshot.IsResultHidden);
            apply.AddValue(snapshot.IsOwn);
            apply.AddValue(snapshot.IsClosed);
            apply.AddValue(snapshot.ClosesAt?.ToUniversalTime());
            apply.AddValue(snapshot.ReadStartedAt.ToUniversalTime());
            _ = apply.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = (object?)snapshot.VotedByMemberId ?? DBNull.Value });
            bool stored = await apply.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return stored;
        }
    }
}
