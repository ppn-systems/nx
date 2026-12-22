// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IAutoAssignStore"/>: hand-written AOT-safe Npgsql commands under
/// forced row-level security. Automatic assignment runs in one transaction under an advisory lock.
/// </summary>
public sealed class PostgresAutoAssignStore : IAutoAssignStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresAutoAssignStore"/>.</summary>
    public PostgresAutoAssignStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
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

    private async Task<AutoAssignResult> AssignAsync(
        OrganizationId organizationId,
        Guid conversationId,
        AutoAssignRequest request,
        bool escalate,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid channelAccountId;
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoutingSql.GetConversationAccount);
            RoutingSessionQueries.Add(first, organizationId.Value);
            RoutingSessionQueries.Add(first, conversationId);
            if (await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false) is not Guid found)
            {
                return new AutoAssignResult(null);
            }

            channelAccountId = found;

            // One inbox is serialized on one node: concurrent attempts queue here and see each other's result.
            await RoutingSessionQueries.LockAccountAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);

            short state;
            Guid[] assignees;
            using (NpgsqlCommand lockCmd = new(RoutingSql.LockConversationForRouting, session.Connection, session.Transaction))
            {
                RoutingSessionQueries.Add(lockCmd, organizationId.Value);
                RoutingSessionQueries.Add(lockCmd, conversationId);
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
            using (NpgsqlCommand update = new(escalate ? RoutingSql.AddEscalationAssignee : RoutingSql.AssignConversation, session.Connection, session.Transaction))
            {
                RoutingSessionQueries.Add(update, organizationId.Value);
                RoutingSessionQueries.Add(update, conversationId);
                RoutingSessionQueries.Add(update, member);
                RoutingSessionQueries.Add(update, now);
                affected = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (affected == 0)
            {
                return new AutoAssignResult(null);
            }

            await RoutingSessionQueries.ExecuteAsync(session, RoutingSql.TouchAgentAssigned, ct, organizationId.Value, channelAccountId, member, now).ConfigureAwait(false);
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
        IReadOnlyList<AgentLoad> loads = await RoutingSessionQueries.ReadLoadsAsync(session, organizationId, candidates, ct).ConfigureAwait(false);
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
            IReadOnlyList<RoutingAgent> pool = await RoutingSessionQueries.ReadAgentsAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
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

        IReadOnlyList<CycleSlot> cycle = await RoutingSessionQueries.ReadCycleAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
        Guid? pick = WeightedCycle.Pick(cycle, eligible);
        if (pick is null)
        {
            IReadOnlyList<RoutingAgent> pool = await RoutingSessionQueries.ReadAgentsAsync(session, organizationId, channelAccountId, ct).ConfigureAwait(false);
            IReadOnlyList<CycleSlot> refill = WeightedCycle.Refill(pool, request.ShuffleEachCycle);
            await RoutingSessionQueries.ExecuteAsync(session, RoutingSql.DeleteCycle, ct, organizationId.Value, channelAccountId).ConfigureAwait(false);
            if (refill.Count > 0)
            {
                Guid[] members = new Guid[refill.Count];
                int[] positions = new int[refill.Count];
                int[] remainings = new int[refill.Count];
                for (int i = 0; i < refill.Count; i++)
                {
                    members[i] = refill[i].MemberId;
                    positions[i] = refill[i].Position;
                    remainings[i] = refill[i].Remaining;
                }

                await RoutingSessionQueries.ExecuteAsync(session, RoutingSql.InsertCycleSlots, ct, organizationId.Value, channelAccountId, members, positions, remainings).ConfigureAwait(false);
            }

            pick = WeightedCycle.Pick(refill, eligible);
        }

        if (pick is { } chosen)
        {
            await RoutingSessionQueries.ExecuteAsync(session, RoutingSql.ConsumeCycleSlot, ct, organizationId.Value, channelAccountId, chosen).ConfigureAwait(false);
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
        if (candidateLoad.Unreplied != currentLoad.Unreplied)
        {
            return candidateLoad.Unreplied < currentLoad.Unreplied;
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
