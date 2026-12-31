// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Customers;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.FollowUps;

namespace Nx.Infrastructure.Persistence.Omnichannel.Customers;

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
        Guid pipelineId,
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
            Add(command, pipelineId == Guid.Empty ? null : pipelineId);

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
    public async Task<CustomerTotals> CountAsync(OrganizationId organizationId, CustomerScope scope, Guid pipelineId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand command = session.CreateFirstCommand(CustomerListSql.Count);
            AddScope(command, organizationId, scope);
            Add(command, scope.Now);
            Add(command, scope.EndOfDay);
            Add(command, pipelineId == Guid.Empty ? null : pipelineId);

            NpgsqlBatchCommand closed = session.AddToFirstBatch(CustomerListSql.CountClosed);
            AddScope(closed, organizationId, scope);
            _ = closed.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = DBNull.Value });
            Add(closed, scope.Now - CustomerListRules.ClosedWindow);
            _ = closed.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = pipelineId == Guid.Empty ? DBNull.Value : pipelineId });

            (int All, int Overdue, int Today, int WithoutFollowUp) total = default;
            int withoutDeal = 0;
            int won = 0;
            int lost = 0;
            List<CustomerStageTotal> stages = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    if (reader.GetInt32(0) != 0)
                    {
                        total = (reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5));
                        withoutDeal = reader.GetInt32(7);
                    }
                    else if (await reader.ReadNullableGuidAsync(1, ct).ConfigureAwait(false) is { } stageId && reader.GetInt32(2) > 0)
                    {
                        stages.Add(new CustomerStageTotal(stageId, reader.GetInt32(2), reader.GetInt64(6)));
                    }
                }

                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    if ((DealOutcome)(byte)reader.GetInt16(0) == DealOutcome.Won)
                    {
                        won = reader.GetInt32(1);
                    }
                    else
                    {
                        lost = reader.GetInt32(1);
                    }
                }
            }

            return new CustomerTotals(total.All, total.Overdue, total.Today, total.WithoutFollowUp, stages)
            {
                WithoutDeal = withoutDeal,
                Won = won,
                Lost = lost,
            };
        }
    }

    /// <inheritdoc />
    public async Task<CustomerPage> ListClosedAsync(
        OrganizationId organizationId,
        CustomerScope scope,
        DealOutcome outcome,
        Guid pipelineId,
        DateTimeOffset since,
        ClosedDealCursor? after,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand command = session.CreateFirstCommand(CustomerListSql.ListClosed);
            AddScope(command, organizationId, scope);
            Add(command, (short)outcome);
            Add(command, since);
            Add(command, pipelineId == Guid.Empty ? null : pipelineId);
            Add(command, after?.DealId);
            Add(command, after?.ClosedAt);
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
