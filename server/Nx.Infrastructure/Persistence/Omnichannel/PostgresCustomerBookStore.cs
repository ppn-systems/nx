// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>PostgreSQL implementation of <see cref="ICustomerBookStore"/>, under forced row-level security.</summary>
public sealed class PostgresCustomerBookStore : ICustomerBookStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresCustomerBookStore"/>.</summary>
    public PostgresCustomerBookStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<CustomerBookPage> ListAsync(
        OrganizationId organizationId,
        CustomerBookScope scope,
        CustomerBookQuery query,
        CustomerBookCursor? after,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            _ = session.CreateFirstCommand(CustomerBookSql.CompileNoPlan);
            NpgsqlBatchCommand command = session.AddToFirstBatch(StatementFor(query.Order, query.Ascending));
            AddFilters(command, organizationId, scope, query);
            // One more than the page says whether another one follows.
            Add(command, limit + 1);
            Add(command, after?.ContactId);
            Add(command, after is not null && InSecondSegment(query, after.Position));
            Add(command, query.Order == CustomerBookOrder.Name ? after?.Name : ValueOf(query.Order, after));

            List<CustomerBookRow> rows = [];
            List<string> names = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                // Past the setting to the page.
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await ReadRowAsync(reader, ct).ConfigureAwait(false));
                    names.Add(reader.GetString(12));
                }
            }

            bool more = rows.Count > limit;
            if (more)
            {
                rows.RemoveAt(limit);
            }

            string lastName = query.Order == CustomerBookOrder.Name && rows.Count > 0 ? names[rows.Count - 1] : string.Empty;
            long position = rows.Count == 0 ? 0 : PositionOf(query.Order, rows[^1], lastName);
            return new CustomerBookPage(rows, more, position, lastName);
        }
    }

    /// <inheritdoc />
    public async Task<CustomerBookCount> CountAsync(
        OrganizationId organizationId,
        CustomerBookScope scope,
        CustomerBookQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(query);

        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            _ = session.CreateFirstCommand(CustomerBookSql.CompileNoPlan);
            NpgsqlBatchCommand command = session.AddToFirstBatch(CustomerBookSql.Count);
            AddFilters(command, organizationId, scope, query);
            Add(command, CustomerBookRules.CountCap + 1);
            int counted;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                _ = await reader.ReadAsync(ct).ConfigureAwait(false);
                counted = reader.GetInt32(0);
            }

            return new CustomerBookCount(Math.Min(counted, CustomerBookRules.CountCap), counted > CustomerBookRules.CountCap);
        }
    }

    /// <inheritdoc />
    public async Task<CustomerDetailsRead?> GetDetailsAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand command = session.CreateFirstCommand(CustomerDetailsSql.Get);
            Add(command, organizationId.Value);
            Add(command, contactId);
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false) ? new CustomerDetailsRead(ReadDetails(reader), reader.GetBoolean(7)) : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<CustomerDetailsWriteResult> SetDetailsAsync(
        OrganizationId organizationId,
        Guid contactId,
        CustomerDetails details,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(details);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using (NpgsqlCommand update = new(CustomerDetailsSql.Set, session.Connection, session.Transaction))
            {
                Add(update, organizationId.Value);
                Add(update, contactId);
                Add(update, details.Version);
                Add(update, (short)details.BirthDay);
                Add(update, (short)details.BirthMonth);
                Add(update, details.BirthYear);
                Add(update, details.Email);
                Add(update, (short)details.Gender);
                Add(update, now);
                CustomerDetails? written = null;
                NpgsqlDataReader reader = await update.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        written = ReadDetails(reader);
                    }
                }

                if (written is not null)
                {
                    await session.CommitAsync(ct).ConfigureAwait(false);
                    return new CustomerDetailsWriteResult(CustomerDetailsWriteStatus.Ok, written);
                }
            }

            // Why nothing was written.
            using NpgsqlCommand read = new(CustomerDetailsSql.Get, session.Connection, session.Transaction);
            Add(read, organizationId.Value);
            Add(read, contactId);
            NpgsqlDataReader current = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (current.ConfigureAwait(false))
            {
                if (!await current.ReadAsync(ct).ConfigureAwait(false))
                {
                    return new CustomerDetailsWriteResult(CustomerDetailsWriteStatus.NotFound, null);
                }

                if (current.GetBoolean(7))
                {
                    return new CustomerDetailsWriteResult(CustomerDetailsWriteStatus.Group, null);
                }

                return current.GetBoolean(6)
                    ? new CustomerDetailsWriteResult(CustomerDetailsWriteStatus.Merged, null)
                    : new CustomerDetailsWriteResult(CustomerDetailsWriteStatus.Stale, ReadDetails(current));
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> CreateAsync(OrganizationId organizationId, NewCustomer customer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(customer);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            if (customer.Phone.Length > 0)
            {
                // As the column phone_digits holds it.
                string digits = string.Concat(customer.Phone.Where(char.IsAsciiDigit));
                using (NpgsqlCommand hold = new(CustomerDetailsSql.LockPhone, session.Connection, session.Transaction))
                {
                    Add(hold, organizationId.Value);
                    Add(hold, digits);
                    _ = await hold.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                List<Guid> holders = [];
                using (NpgsqlCommand find = new(CustomerDetailsSql.ListPhoneHolders, session.Connection, session.Transaction))
                {
                    Add(find, organizationId.Value);
                    Add(find, digits);
                    Add(find, CustomerBookRules.MaxPhoneHolders);
                    NpgsqlDataReader reader = await find.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(ct).ConfigureAwait(false))
                        {
                            holders.Add(reader.GetGuid(0));
                        }
                    }
                }

                if (holders.Count > 0)
                {
                    return holders;
                }
            }

            using (NpgsqlCommand insert = new(CustomerDetailsSql.Insert, session.Connection, session.Transaction))
            {
                Add(insert, organizationId.Value);
                Add(insert, customer.ContactId);
                Add(insert, customer.DisplayName);
                Add(insert, customer.Phone.Length == 0 ? null : customer.Phone);
                Add(insert, (short)customer.Details.BirthDay);
                Add(insert, (short)customer.Details.BirthMonth);
                Add(insert, customer.Details.BirthYear);
                Add(insert, customer.Details.Email);
                Add(insert, (short)customer.Details.Gender);
                Add(insert, customer.CreatedBy);
                Add(insert, customer.CreatedAt);
                _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return [];
        }
    }

    private static string StatementFor(CustomerBookOrder order, bool ascending)
        => order switch
        {
            CustomerBookOrder.LastMessage => CustomerBookSql.ByLastMessage,
            CustomerBookOrder.Name => ascending ? CustomerBookSql.ByNameUp : CustomerBookSql.ByNameDown,
            CustomerBookOrder.TimesBought => ascending ? CustomerBookSql.ByTimesBoughtUp : CustomerBookSql.ByTimesBoughtDown,
            CustomerBookOrder.LastPurchase => ascending ? CustomerBookSql.ByLastPurchaseUp : CustomerBookSql.ByLastPurchaseDown,
            CustomerBookOrder.Added => ascending ? CustomerBookSql.ByAddedUp : CustomerBookSql.ByAddedDown,
            _ => throw new ArgumentOutOfRangeException(nameof(order)),
        };

    // Zero is a value of the times bought: smallest first, those who never bought are the first segment.
    private static bool InSecondSegment(CustomerBookQuery query, long position)
        => query.Order switch
        {
            CustomerBookOrder.Name => position != 0,
            CustomerBookOrder.TimesBought => query.Ascending ? position > 0 : position == 0,
            CustomerBookOrder.LastMessage or CustomerBookOrder.LastPurchase => position == 0,
            CustomerBookOrder.Added => false,
            _ => false,
        };

    private static object? ValueOf(CustomerBookOrder order, CustomerBookCursor? after)
    {
        if (after is null)
        {
            return null;
        }

        return order == CustomerBookOrder.TimesBought
            ? (int)Math.Clamp(after.Position, 0, int.MaxValue)
            : FromPosition(after.Position);
    }

    // Times travel as microseconds, the precision PostgreSQL keeps, so that the next page starts exactly after the row.
    private static long ToPosition(DateTimeOffset? at)
        => at is { } time ? (time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / TimeSpan.TicksPerMicrosecond : 0;

    private static DateTimeOffset FromPosition(long position)
    {
        long ticks = Math.Clamp(position, 0, (DateTimeOffset.MaxValue.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / TimeSpan.TicksPerMicrosecond);
        return DateTimeOffset.UnixEpoch.AddTicks(ticks * TimeSpan.TicksPerMicrosecond);
    }

    private static long PositionOf(CustomerBookOrder order, CustomerBookRow row, string name)
        => order switch
        {
            CustomerBookOrder.LastMessage => ToPosition(row.LastMessageAt),
            CustomerBookOrder.Name => name.Length == 0 ? 1 : 0,
            CustomerBookOrder.TimesBought => row.TimesBought,
            CustomerBookOrder.LastPurchase => ToPosition(row.LastPurchaseAt),
            CustomerBookOrder.Added => ToPosition(row.AddedAt),
            _ => 0,
        };

    private static void AddFilters(NpgsqlBatchCommand command, OrganizationId organizationId, CustomerBookScope scope, CustomerBookQuery query)
    {
        string digits = CustomerBookRules.PhoneDigits(query.Text);
        Add(command, organizationId.Value);
        Add(command, scope.MemberId);
        Add(command, !scope.SeesEveryContact);
        Add(command, query.Text.Length == 0 ? null : query.Text);
        Add(command, digits.Length == 0 ? null : digits);
        Add(command, query.StageId == Guid.Empty ? null : query.StageId);
        Add(command, query.TagIds.Count == 0 ? null : query.TagIds.ToArray());
        Add(command, query.AssigneeMemberId == Guid.Empty ? null : query.AssigneeMemberId);
        Add(command, query.Unassigned);
        Add(command, query.Phone == InboxPhoneFilter.Any ? null : query.Phone == InboxPhoneFilter.WithPhone);
        Add(command, query.ChannelAccountIds.Count == 0 ? null : query.ChannelAccountIds.ToArray());
        Add(command, query.Bought switch
        {
            CustomerBoughtFilter.Bought => true,
            CustomerBoughtFilter.NotBought => false,
            CustomerBoughtFilter.Any => null,
            _ => (bool?)null,
        });
        Add(command, query.AddedFrom);
        Add(command, query.AddedTo);
    }

    private static async Task<CustomerBookRow> ReadRowAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        short[] kinds = await reader.GetFieldValueAsync<short[]>(3, ct).ConfigureAwait(false);
        return new CustomerBookRow
        {
            ContactId = reader.GetGuid(0),
            DisplayName = reader.GetString(1),
            MaskedPhone = CustomerBookRules.MaskPhone(reader.GetString(2)),
            ChannelKinds = [.. kinds.Select(static kind => (ChannelKind)(byte)kind)],
            StageId = await reader.ReadNullableGuidAsync(4, ct).ConfigureAwait(false) ?? Guid.Empty,
            TagIds = await reader.GetFieldValueAsync<Guid[]>(5, ct).ConfigureAwait(false),
            AssigneeMemberIds = await reader.GetFieldValueAsync<Guid[]>(6, ct).ConfigureAwait(false),
            TimesBought = reader.GetInt32(7),
            LastPurchaseAt = await reader.ReadNullableDateTimeOffsetAsync(8, ct).ConfigureAwait(false),
            LastMessageAt = await reader.ReadNullableDateTimeOffsetAsync(9, ct).ConfigureAwait(false),
            AddedAt = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
            ConversationId = await reader.ReadNullableGuidAsync(11, ct).ConfigureAwait(false) ?? Guid.Empty,
        };
    }

    private static CustomerDetails ReadDetails(NpgsqlDataReader reader)
        => new(
            reader.GetInt64(0),
            (byte)reader.GetInt16(1),
            (byte)reader.GetInt16(2),
            reader.GetInt16(3),
            reader.GetString(4),
            (MemberGender)(byte)reader.GetInt16(5));

    private static void Add(NpgsqlBatchCommand command, object? value)
        => _ = command.Parameters.AddWithValue(value ?? DBNull.Value);

    private static void Add(NpgsqlCommand command, object? value)
        => _ = command.Parameters.AddWithValue(value ?? DBNull.Value);
}
