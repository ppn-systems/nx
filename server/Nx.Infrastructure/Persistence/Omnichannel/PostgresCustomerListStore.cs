// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>PostgreSQL implementation of <see cref="ICustomerListStore"/>: one statement a read, under forced row-level security.</summary>
public sealed class PostgresCustomerListStore : ICustomerListStore
{
    private const int DealOrdinal = 6;
    private const int FollowUpOrdinal = 20;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresCustomerListStore"/>.</summary>
    public PostgresCustomerListStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<CustomerPage> ListAsync(
        OrganizationId organizationId,
        CustomerScope scope,
        CustomerListFilter filter,
        Guid stageId,
        CustomerCursor? after,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand command = session.CreateFirstCommand(CustomerListSql.List);
            AddScope(command, organizationId, scope);
            Add(command, stageId == Guid.Empty ? null : stageId);
            Add(command, (short)filter);
            Add(command, scope.Now);
            Add(command, scope.EndOfDay);
            Add(command, after?.ContactId);
            Add(command, after is { HasFollowUp: false });
            Add(command, after?.At);
            // One more than the page says whether another one follows.
            Add(command, limit + 1);

            List<CustomerRecord> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await ReadCustomerAsync(reader, ct).ConfigureAwait(false));
                }
            }

            bool more = rows.Count > limit;
            if (more)
            {
                rows.RemoveAt(limit);
            }

            return new CustomerPage(rows, more);
        }
    }

    /// <inheritdoc />
    public async Task<CustomerTotals> CountAsync(OrganizationId organizationId, CustomerScope scope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand command = session.CreateFirstCommand(CustomerListSql.Count);
            AddScope(command, organizationId, scope);
            Add(command, scope.Now);
            Add(command, scope.EndOfDay);

            (int All, int Overdue, int Today, int WithoutFollowUp) total = default;
            List<CustomerStageTotal> stages = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    if (reader.GetInt32(0) != 0)
                    {
                        total = (reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5));
                    }
                    else if (await reader.ReadNullableGuidAsync(1, ct).ConfigureAwait(false) is { } stageId)
                    {
                        stages.Add(new CustomerStageTotal(stageId, reader.GetInt32(2), reader.GetInt64(6)));
                    }
                }
            }

            return new CustomerTotals(total.All, total.Overdue, total.Today, total.WithoutFollowUp, stages);
        }
    }

    private static void AddScope(NpgsqlBatchCommand command, OrganizationId organizationId, CustomerScope scope)
    {
        Add(command, organizationId.Value);
        Add(command, scope.MemberId);
        Add(command, !scope.SeesEveryContact);
        Add(command, scope.Mine);
    }

    private static async Task<CustomerRecord> ReadCustomerAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Guid? conversationId = await reader.ReadNullableGuidAsync(2, ct).ConfigureAwait(false);
        return new CustomerRecord
        {
            ContactId = reader.GetGuid(0),
            DisplayName = reader.GetString(1),
            ConversationId = conversationId ?? Guid.Empty,
            AssigneeMemberIds = conversationId is null ? [] : await reader.GetFieldValueAsync<Guid[]>(3, ct).ConfigureAwait(false),
            LastMessageAt = await reader.ReadNullableDateTimeOffsetAsync(4, ct).ConfigureAwait(false),
            ChannelKind = conversationId is null ? default : (ChannelKind)(byte)reader.GetInt16(5),
            Deal = await reader.IsDBNullAsync(DealOrdinal, ct).ConfigureAwait(false)
                ? null
                : await DealSessionQueries.ReadRowAsync(reader, DealOrdinal, ct).ConfigureAwait(false),
            FollowUp = await reader.IsDBNullAsync(FollowUpOrdinal, ct).ConfigureAwait(false)
                ? null
                : await FollowUpSessionQueries.ReadAsync(reader, ct, FollowUpOrdinal).ConfigureAwait(false),
        };
    }

    private static void Add(NpgsqlBatchCommand command, object? value)
        => _ = command.Parameters.AddWithValue(value ?? DBNull.Value);
}
