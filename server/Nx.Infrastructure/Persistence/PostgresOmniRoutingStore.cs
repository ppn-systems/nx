// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// PostgreSQL implementation of <see cref="IOmniRoutingStore"/>: hand-written AOT-safe Npgsql commands under
/// forced row-level security. Automatic assignment runs in one transaction under an advisory lock.
/// </summary>
public sealed class PostgresOmniRoutingStore : IOmniRoutingStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresOmniRoutingStore"/>.</summary>
    public PostgresOmniRoutingStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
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
            return await ReadAgentsAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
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

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using (NpgsqlCommand exists = new(OmniRoutingSql.ChannelAccountExists, session.Connection, session.Transaction))
            {
                Add(exists, organizationId.Value);
                Add(exists, settings.ChannelAccountId);
                if (await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return null;
                }
            }

            // Same advisory lock as assignment: a settings change never interleaves with a pick.
            await LockAccountAsync(session, organizationId, settings.ChannelAccountId, ct).ConfigureAwait(false);

            int version;
            using (NpgsqlCommand upsert = new(OmniRoutingSql.UpsertSettings, session.Connection, session.Transaction))
            {
                Add(upsert, organizationId.Value);
                Add(upsert, settings.ChannelAccountId);
                Add(upsert, (short)settings.Mode);
                Add(upsert, (short)settings.OnlinePolicy);
                Add(upsert, (short)settings.Visibility);
                Add(upsert, settings.ShuffleEachCycle);
                Add(upsert, settings.AutoAssignFirstReplier);
                Add(upsert, settings.MaxUnrepliedPerAgent);
                Add(upsert, settings.KeepReturningCustomerAgent);
                Add(upsert, settings.EscalateUnreadAfterMinutes);
                Add(upsert, settings.EscalationMaxExtraAgents);
                Add(upsert, settings.UseWorkingHours);
                Add(upsert, settings.UtcOffsetMinutes);
                Add(upsert, SerializeWorkingDays(settings.WorkingDays));
                Add(upsert, (short)settings.OffHoursPolicy);
                Add(upsert, _timeProvider.GetUtcNow());
                Add(upsert, updatedBy.Value);
                version = (int)(await upsert.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 1);
            }

            Guid[] memberIds = new Guid[agents.Count];
            for (int i = 0; i < memberIds.Length; i++)
            {
                memberIds[i] = agents[i].MemberId;
            }

            await ExecuteAsync(session, OmniRoutingSql.DeleteRemovedAgents, ct, organizationId.Value, settings.ChannelAccountId, memberIds).ConfigureAwait(false);
            await ExecuteAsync(session, OmniRoutingSql.DeleteRemovedCycleSlots, ct, organizationId.Value, settings.ChannelAccountId, memberIds).ConfigureAwait(false);
            for (int i = 0; i < agents.Count; i++)
            {
                await ExecuteAsync(
                    session,
                    OmniRoutingSql.UpsertAgent,
                    ct,
                    organizationId.Value,
                    settings.ChannelAccountId,
                    agents[i].MemberId,
                    agents[i].Weight,
                    agents[i].SortOrder).ConfigureAwait(false);
            }

            if (resetCycle)
            {
                await ExecuteAsync(session, OmniRoutingSql.DeleteCycle, ct, organizationId.Value, settings.ChannelAccountId).ConfigureAwait(false);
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
            await LockAccountAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
            await ExecuteAsync(session, OmniRoutingSql.DeleteCycle, ct, organizationId.Value, channelAccountId).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CycleSlot>> GetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await ReadCycleAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<AgentAvailability> GetAvailabilityAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniRoutingSql.GetAvailability, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, memberId.Value);
            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return scalar is short value ? (AgentAvailability)value : AgentAvailability.Available;
        }
    }

    /// <inheritdoc />
    public async Task SetAvailabilityAsync(
        OrganizationId organizationId,
        MemberId memberId,
        AgentAvailability availability,
        MemberId updatedBy,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            await ExecuteAsync(
                session,
                OmniRoutingSql.UpsertAvailability,
                ct,
                organizationId.Value,
                memberId.Value,
                (short)availability,
                _timeProvider.GetUtcNow(),
                updatedBy.Value).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AgentStatus>> ListAvailabilityAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniRoutingSql.ListAvailability, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);

            List<AgentStatus> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(new AgentStatus(reader.GetGuid(0), (AgentAvailability)(byte)reader.GetInt16(1)));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AgentLoad>> GetLoadsAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await ReadLoadsAsync(session, organizationId, memberIds, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<AutoAssignResult> TryAutoAssignAsync(
        OrganizationId organizationId,
        Guid conversationId,
        AutoAssignRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await this.AssignAsync(organizationId, conversationId, request, escalate: false, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AutoAssignResult> TryEscalateAsync(
        OrganizationId organizationId,
        Guid conversationId,
        AutoAssignRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await this.AssignAsync(organizationId, conversationId, request, escalate: true, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<QueuedConversation>> ListQueuedConversationsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniRoutingSql.ListQueuedConversations, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, channelAccountId);
            Add(cmd, limit);

            List<QueuedConversation> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    DateTimeOffset? waiting = await reader.IsDBNullAsync(2, ct).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(2, ct).ConfigureAwait(false);
                    rows.Add(new QueuedConversation(reader.GetGuid(0), reader.GetGuid(1), waiting));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListAutoRoutedAccountsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniRoutingSql.ListAutoRoutedAccounts, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);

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
    public async Task<IReadOnlyList<EscalationCandidate>> ListEscalationCandidatesAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmniRoutingSql.ListEscalationCandidates, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, now.ToUniversalTime());
            Add(cmd, limit);

            List<EscalationCandidate> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(new EscalationCandidate(reader.GetGuid(0), reader.GetGuid(1), reader.GetInt32(2)));
                }
            }

            return rows;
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
        using NpgsqlCommand cmd = new(OmniRoutingSql.GetSettings, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, channelAccountId);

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

    private static async Task<IReadOnlyList<RoutingAgent>> ReadAgentsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmniRoutingSql.GetAgents, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, channelAccountId);

        List<RoutingAgent> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                DateTimeOffset? last = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                    ? null
                    : await reader.GetFieldValueAsync<DateTimeOffset>(3, ct).ConfigureAwait(false);
                rows.Add(new RoutingAgent(reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2), last));
            }
        }

        return rows;
    }

    private static async Task<IReadOnlyList<CycleSlot>> ReadCycleAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmniRoutingSql.GetCycle, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, channelAccountId);

        List<CycleSlot> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new CycleSlot(reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2)));
            }
        }

        return rows;
    }

    private static async Task<IReadOnlyList<AgentLoad>> ReadLoadsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct)
    {
        if (memberIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = new Guid[memberIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = memberIds[i];
        }

        using NpgsqlCommand cmd = new(OmniRoutingSql.GetLoads, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, ids);

        List<AgentLoad> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new AgentLoad(reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2)));
            }
        }

        return rows;
    }

    private static async Task LockAccountAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid channelAccountId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmniRoutingSql.AdvisoryLock, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, channelAccountId);
        _ = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
    }

    private static async Task ExecuteAsync(OrganizationDbSession session, string sql, CancellationToken ct, params object[] values)
    {
        using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        for (int i = 0; i < values.Length; i++)
        {
            Add(cmd, values[i]);
        }

        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    private async Task<AutoAssignResult> AssignAsync(
        OrganizationId organizationId,
        Guid conversationId,
        AutoAssignRequest request,
        bool escalate,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid channelAccountId;
            using (NpgsqlCommand account = new(OmniRoutingSql.GetConversationAccount, session.Connection, session.Transaction))
            {
                Add(account, organizationId.Value);
                Add(account, conversationId);
                if (await account.ExecuteScalarAsync(ct).ConfigureAwait(false) is not Guid found)
                {
                    return new AutoAssignResult(null);
                }

                channelAccountId = found;
            }

            // One inbox is serialized on one node: concurrent attempts queue here and see each other's result.
            await LockAccountAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);

            short state;
            Guid[] assignees;
            using (NpgsqlCommand lockCmd = new(OmniRoutingSql.LockConversationForRouting, session.Connection, session.Transaction))
            {
                Add(lockCmd, organizationId.Value);
                Add(lockCmd, conversationId);
                NpgsqlDataReader reader = await lockCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return new AutoAssignResult(null);
                    }

                    state = reader.GetInt16(0);
                    assignees = await reader.GetFieldValueAsync<Guid[]>(1, ct).ConfigureAwait(false);
                }
            }

            bool open = state == (short)ConversationState.Open;
            if (!open || (escalate ? assignees.Length == 0 : assignees.Length > 0))
            {
                return new AutoAssignResult(null);
            }

            List<Guid> candidates = [];
            for (int i = 0; i < request.Candidates.Count; i++)
            {
                Guid candidate = request.Candidates[i];
                if (Array.IndexOf(assignees, candidate) < 0 && !candidates.Contains(candidate))
                {
                    candidates.Add(candidate);
                }
            }

            Guid? chosen = null;
            if (request.StickyMemberId is { } sticky && !escalate && Array.IndexOf(assignees, sticky) < 0)
            {
                chosen = sticky;
            }
            else if (candidates.Count > 0)
            {
                chosen = await PickAsync(session, organizationId, channelAccountId, request, candidates, ct).ConfigureAwait(false);
            }

            if (chosen is not { } member)
            {
                return new AutoAssignResult(null);
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            int affected;
            using (NpgsqlCommand update = new(escalate ? OmniRoutingSql.AddEscalationAssignee : OmniRoutingSql.AssignConversation, session.Connection, session.Transaction))
            {
                Add(update, organizationId.Value);
                Add(update, conversationId);
                Add(update, member);
                Add(update, now);
                affected = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (affected == 0)
            {
                return new AutoAssignResult(null);
            }

            await ExecuteAsync(session, OmniRoutingSql.TouchAgentAssigned, ct, organizationId.Value, channelAccountId, member, now).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new AutoAssignResult(member);
        }
    }

    private static async Task<Guid?> PickAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid channelAccountId,
        AutoAssignRequest request,
        List<Guid> candidates,
        CancellationToken ct)
    {
        IReadOnlyList<AgentLoad> loads = await ReadLoadsAsync(session, organizationId, candidates, ct).ConfigureAwait(false);
        Dictionary<Guid, AgentLoad> byMember = [];
        for (int i = 0; i < loads.Count; i++)
        {
            byMember[loads[i].MemberId] = loads[i];
        }

        List<Guid> eligible = [];
        for (int i = 0; i < candidates.Count; i++)
        {
            _ = byMember.TryGetValue(candidates[i], out AgentLoad load);
            if (request.MaxUnrepliedPerAgent <= 0 || load.Unreplied < request.MaxUnrepliedPerAgent)
            {
                eligible.Add(candidates[i]);
            }
        }

        if (eligible.Count == 0)
        {
            return null;
        }

        if (request.Mode == RoutingMode.LoadBalanced)
        {
            IReadOnlyList<RoutingAgent> pool = await ReadAgentsAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
            Dictionary<Guid, DateTimeOffset?> lastAssigned = [];
            for (int i = 0; i < pool.Count; i++)
            {
                lastAssigned[pool[i].MemberId] = pool[i].LastAssignedAt;
            }

            Guid best = eligible[0];
            for (int i = 1; i < eligible.Count; i++)
            {
                if (IsBetter(eligible[i], best, byMember, lastAssigned))
                {
                    best = eligible[i];
                }
            }

            return best;
        }

        IReadOnlyList<CycleSlot> cycle = await ReadCycleAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
        Guid? pick = WeightedCycle.Pick(cycle, eligible);
        if (pick is null)
        {
            IReadOnlyList<RoutingAgent> pool = await ReadAgentsAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
            IReadOnlyList<CycleSlot> refill = WeightedCycle.Refill(pool, request.ShuffleEachCycle);
            await ExecuteAsync(session, OmniRoutingSql.DeleteCycle, ct, organizationId.Value, channelAccountId).ConfigureAwait(false);
            for (int i = 0; i < refill.Count; i++)
            {
                await ExecuteAsync(
                    session,
                    OmniRoutingSql.InsertCycleSlot,
                    ct,
                    organizationId.Value,
                    channelAccountId,
                    refill[i].MemberId,
                    refill[i].Position,
                    refill[i].Remaining).ConfigureAwait(false);
            }

            pick = WeightedCycle.Pick(refill, eligible);
        }

        if (pick is { } chosen)
        {
            await ExecuteAsync(session, OmniRoutingSql.ConsumeCycleSlot, ct, organizationId.Value, channelAccountId, chosen).ConfigureAwait(false);
        }

        return pick;
    }

    private static bool IsBetter(
        Guid candidate,
        Guid current,
        Dictionary<Guid, AgentLoad> loads,
        Dictionary<Guid, DateTimeOffset?> lastAssigned)
    {
        _ = loads.TryGetValue(candidate, out AgentLoad candidateLoad);
        _ = loads.TryGetValue(current, out AgentLoad currentLoad);
        if (candidateLoad.OpenAssigned != currentLoad.OpenAssigned)
        {
            return candidateLoad.OpenAssigned < currentLoad.OpenAssigned;
        }

        _ = lastAssigned.TryGetValue(candidate, out DateTimeOffset? candidateLast);
        _ = lastAssigned.TryGetValue(current, out DateTimeOffset? currentLast);
        if (candidateLast is null)
        {
            return currentLast is not null;
        }

        return currentLast is not null && candidateLast < currentLast;
    }
}
