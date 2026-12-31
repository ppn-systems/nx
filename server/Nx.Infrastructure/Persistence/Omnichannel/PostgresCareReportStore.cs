// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Reports;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>PostgreSQL implementation of <see cref="ICareReportStore"/> under forced row-level security.</summary>
public sealed class PostgresCareReportStore : ICareReportStore
{
    private const long SecondsPerDay = 86_400;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresCareReportStore"/>.</summary>
    public PostgresCareReportStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<CareReport?> ReadAsync(
        OrganizationId organizationId,
        CareReportPeriod period,
        Guid? channelAccountId,
        int memberLimit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(memberLimit);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            if (channelAccountId is { } account)
            {
                using NpgsqlCommand exists = new(RoutingSql.ChannelAccountExists, session.Connection, session.Transaction);
                _ = exists.Parameters.AddWithValue(organizationId.Value);
                _ = exists.Parameters.AddWithValue(account);
                if (await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return null;
                }
            }

            CareNow now = await ReadNowAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);

            int offsetSeconds = (int)period.UtcOffset.TotalSeconds;
            long firstDay = (period.FromUtc.ToUnixTimeSeconds() + offsetSeconds) / SecondsPerDay;
            CareFigures[] days = new CareFigures[period.Days];
            Array.Fill(days, CareFigures.Empty);
            CareFigures totals = CareFigures.Empty;

            NpgsqlCommand conversations = PeriodCommand(CareReportSql.NewConversationsPerDay, session, organizationId, period, channelAccountId, offsetSeconds);
            await using (conversations.ConfigureAwait(false))
            {
                NpgsqlDataReader reader = await conversations.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        int index = (int)(reader.GetInt64(0) - firstDay);
                        int count = reader.GetInt32(1);
                        days[index] = days[index] with { NewConversations = count };
                        totals = totals with { NewConversations = totals.NewConversations + count };
                    }
                }
            }

            NpgsqlCommand messages = PeriodCommand(CareReportSql.MessageCountsPerDay, session, organizationId, period, channelAccountId, offsetSeconds);
            await using (messages.ConfigureAwait(false))
            {
                NpgsqlDataReader reader = await messages.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        int index = (int)(reader.GetInt64(0) - firstDay);
                        int received = reader.GetInt32(1);
                        int replies = reader.GetInt32(2);
                        days[index] = days[index] with { CustomerMessages = received, Replies = replies };
                        totals = totals with { CustomerMessages = totals.CustomerMessages + received, Replies = totals.Replies + replies };
                    }
                }
            }

            NpgsqlCommand waits = PeriodCommand(CareReportSql.WaitsPerDay, session, organizationId, period, channelAccountId, offsetSeconds);
            await using (waits.ConfigureAwait(false))
            {
                NpgsqlDataReader reader = await waits.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        if (await reader.IsDBNullAsync(0, ct).ConfigureAwait(false))
                        {
                            totals = WithWaits(totals, reader);
                        }
                        else
                        {
                            int index = (int)(reader.GetInt64(0) - firstDay);
                            days[index] = WithWaits(days[index], reader);
                        }
                    }
                }
            }

            List<CareMember> members = [];
            NpgsqlCommand perMember = new(CareReportSql.Members, session.Connection, session.Transaction);
            await using (perMember.ConfigureAwait(false))
            {
                AddScope(perMember, organizationId, channelAccountId);
                _ = perMember.Parameters.AddWithValue(period.FromUtc);
                _ = perMember.Parameters.AddWithValue(period.ToUtc);
                _ = perMember.Parameters.AddWithValue(memberLimit + 1);

                NpgsqlDataReader reader = await perMember.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        members.Add(new CareMember(
                            reader.GetGuid(0),
                            reader.GetString(1),
                            reader.GetBoolean(2),
                            reader.GetInt32(3),
                            reader.GetInt32(4),
                            reader.GetInt64(5),
                            reader.GetInt32(6)));
                    }
                }
            }

            bool truncated = members.Count > memberLimit;
            if (truncated)
            {
                members.RemoveAt(memberLimit);
            }

            CareDay[] dated = new CareDay[days.Length];
            for (int i = 0; i < days.Length; i++)
            {
                dated[i] = new CareDay(period.FromUtc.AddDays(i), days[i]);
            }

            return new CareReport(now, totals, dated, members, truncated);
        }
    }

    private static CareFigures WithWaits(CareFigures figures, NpgsqlDataReader reader)
        => figures with
        {
            AnsweredWaits = reader.GetInt32(1),
            MedianWaitMs = reader.GetInt64(2),
            P90WaitMs = reader.GetInt64(3),
            Within5Minutes = reader.GetInt32(4),
            Within15Minutes = reader.GetInt32(5),
            Within60Minutes = reader.GetInt32(6),
        };

    private static async Task<CareNow> ReadNowAsync(OrganizationDbSession session, OrganizationId organizationId, Guid? channelAccountId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(CareReportSql.Now, session.Connection, session.Transaction);
        AddScope(cmd, organizationId, channelAccountId);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            _ = await reader.ReadAsync(ct).ConfigureAwait(false);
            DateTimeOffset? since = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(3, ct).ConfigureAwait(false);
            return new CareNow(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), since);
        }
    }

    private static void AddScope(NpgsqlCommand cmd, OrganizationId organizationId, Guid? channelAccountId)
    {
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(channelAccountId is { } account ? account : DBNull.Value);
    }

    private static NpgsqlCommand PeriodCommand(
        string sql,
        OrganizationDbSession session,
        OrganizationId organizationId,
        CareReportPeriod period,
        Guid? channelAccountId,
        int offsetSeconds)
    {
        NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        AddScope(cmd, organizationId, channelAccountId);
        _ = cmd.Parameters.AddWithValue(period.FromUtc);
        _ = cmd.Parameters.AddWithValue(period.ToUtc);
        _ = cmd.Parameters.AddWithValue(offsetSeconds);
        return cmd;
    }
}
