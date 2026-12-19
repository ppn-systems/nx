// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IRoutingSettingsStore"/>: hand-written AOT-safe Npgsql commands under
/// forced row-level security. Settings, agent pool and cycle reads and writes share the account advisory lock with assignment.
/// </summary>
public sealed class PostgresRoutingSettingsStore : IRoutingSettingsStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresRoutingSettingsStore"/>.</summary>
    public PostgresRoutingSettingsStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<RoutingSettings> GetSettingsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await ReadSettingsAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoutingAgent>> GetAgentsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await RoutingSessionQueries.ReadAgentsAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListPoolMemberIdsAsync(OrganizationId organizationId, IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(channelAccountIds);
        if (channelAccountIds.Count == 0)
        {
            return [];
        }

        Guid[] accountIds = new Guid[channelAccountIds.Count];
        for (int i = 0; i < accountIds.Length; i++)
        {
            accountIds[i] = channelAccountIds[i];
        }

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RoutingSql.ListPoolMemberIds, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.Add(new NpgsqlParameter
            {
                Value = accountIds,
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
            });

            List<Guid> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(reader.GetGuid(0));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<RoutingSettings?> SaveSettingsAsync(
        OrganizationId organizationId,
        RoutingSettings settings,
        IReadOnlyList<RoutingAgent> agents,
        bool resetCycle,
        MemberId updatedBy,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(agents);

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoutingSql.ChannelAccountExists);
            RoutingSessionQueries.Add(first, organizationId.Value);
            RoutingSessionQueries.Add(first, settings.ChannelAccountId);
            if (await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false) is null)
            {
                return null;
            }

            // Same advisory lock as assignment: a settings change never interleaves with a pick.
            await RoutingSessionQueries.LockAccountAsync(session, organizationId, settings.ChannelAccountId, ct).ConfigureAwait(false);

            int version;
            using (NpgsqlCommand upsert = new(RoutingSql.UpsertSettings, session.Connection, session.Transaction))
            {
                RoutingSessionQueries.Add(upsert, organizationId.Value);
                RoutingSessionQueries.Add(upsert, settings.ChannelAccountId);
                RoutingSessionQueries.Add(upsert, (short)settings.Mode);
                RoutingSessionQueries.Add(upsert, (short)settings.OnlinePolicy);
                RoutingSessionQueries.Add(upsert, (short)settings.Visibility);
                RoutingSessionQueries.Add(upsert, settings.ShuffleEachCycle);
                RoutingSessionQueries.Add(upsert, settings.AutoAssignFirstReplier);
                RoutingSessionQueries.Add(upsert, settings.MaxUnrepliedPerAgent);
                RoutingSessionQueries.Add(upsert, settings.KeepReturningCustomerAgent);
                RoutingSessionQueries.Add(upsert, settings.EscalateUnreadAfterMinutes);
                RoutingSessionQueries.Add(upsert, settings.EscalationMaxExtraAgents);
                RoutingSessionQueries.Add(upsert, settings.UseWorkingHours);
                RoutingSessionQueries.Add(upsert, settings.UtcOffsetMinutes);
                RoutingSessionQueries.Add(upsert, SerializeWorkingDays(settings.WorkingDays));
                RoutingSessionQueries.Add(upsert, (short)settings.OffHoursPolicy);
                RoutingSessionQueries.Add(upsert, _timeProvider.GetUtcNow());
                RoutingSessionQueries.Add(upsert, updatedBy.Value);
                version = (int)(await upsert.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 1);
            }

            Guid[] memberIds = new Guid[agents.Count];
            for (int i = 0; i < memberIds.Length; i++)
            {
                memberIds[i] = agents[i].MemberId;
            }

            await RoutingSessionQueries.ExecuteAsync(session, RoutingSql.DeleteRemovedAgents, ct, organizationId.Value, settings.ChannelAccountId, memberIds).ConfigureAwait(false);
            await RoutingSessionQueries.ExecuteAsync(session, RoutingSql.DeleteRemovedCycleSlots, ct, organizationId.Value, settings.ChannelAccountId, memberIds).ConfigureAwait(false);
            for (int i = 0; i < agents.Count; i++)
            {
                await RoutingSessionQueries.ExecuteAsync(
                    session,
                    RoutingSql.UpsertAgent,
                    ct,
                    organizationId.Value,
                    settings.ChannelAccountId,
                    agents[i].MemberId,
                    agents[i].Weight,
                    agents[i].SortOrder).ConfigureAwait(false);
            }

            if (resetCycle)
            {
                await RoutingSessionQueries.ExecuteAsync(session, RoutingSql.DeleteCycle, ct, organizationId.Value, settings.ChannelAccountId).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return settings with { Version = version };
        }
    }

    /// <inheritdoc />
    public async Task ResetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            await RoutingSessionQueries.LockAccountAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
            await RoutingSessionQueries.ExecuteAsync(session, RoutingSql.DeleteCycle, ct, organizationId.Value, channelAccountId).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CycleSlot>> GetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await RoutingSessionQueries.ReadCycleAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
        }
    }

    internal static string SerializeWorkingDays(IReadOnlyList<WorkingDay> days)
    {
        StringBuilder sb = new("[");
        for (int i = 0; i < days.Count; i++)
        {
            if (i > 0)
            {
                _ = sb.Append(',');
            }

            _ = sb.Append("{\"d\":").Append(days[i].DayOfWeek.ToString(CultureInfo.InvariantCulture))
                .Append(",\"s\":").Append(days[i].StartMinute.ToString(CultureInfo.InvariantCulture))
                .Append(",\"e\":").Append(days[i].EndMinute.ToString(CultureInfo.InvariantCulture))
                .Append('}');
        }

        return sb.Append(']').ToString();
    }

    internal static IReadOnlyList<WorkingDay> ParseWorkingDays(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        List<WorkingDay> days = [];
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        foreach (JsonElement item in document.RootElement.EnumerateArray())
        {
            days.Add(new WorkingDay(
                (byte)item.GetProperty("d").GetInt32(),
                (short)item.GetProperty("s").GetInt32(),
                (short)item.GetProperty("e").GetInt32()));
        }

        return days;
    }

    private static async Task<RoutingSettings> ReadSettingsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoutingSql.GetSettings, session.Connection, session.Transaction);
        RoutingSessionQueries.Add(cmd, organizationId.Value);
        RoutingSessionQueries.Add(cmd, channelAccountId);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return RoutingSettings.CreateDefault(channelAccountId);
            }

            return new RoutingSettings
            {
                ChannelAccountId = reader.GetGuid(0),
                Mode = (RoutingMode)(byte)reader.GetInt16(1),
                OnlinePolicy = (OnlinePolicy)(byte)reader.GetInt16(2),
                Visibility = (VisibilityMode)(byte)reader.GetInt16(3),
                ShuffleEachCycle = reader.GetBoolean(4),
                AutoAssignFirstReplier = reader.GetBoolean(5),
                MaxUnrepliedPerAgent = reader.GetInt32(6),
                KeepReturningCustomerAgent = reader.GetBoolean(7),
                EscalateUnreadAfterMinutes = reader.GetInt32(8),
                EscalationMaxExtraAgents = reader.GetInt32(9),
                UseWorkingHours = reader.GetBoolean(10),
                UtcOffsetMinutes = reader.GetInt16(11),
                WorkingDays = ParseWorkingDays(reader.GetString(12)),
                OffHoursPolicy = (OffHoursPolicy)(byte)reader.GetInt16(13),
                Version = reader.GetInt32(14),
            };
        }
    }
}
