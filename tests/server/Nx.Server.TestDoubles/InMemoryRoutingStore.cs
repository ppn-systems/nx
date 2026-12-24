// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Server.TestDoubles;

/// <summary>
/// In-memory routing ports (settings, availability, auto-assign, queue) over an <see cref="InMemoryOmnichannelStore"/>. A single lock plays the
/// role of the PostgreSQL advisory lock, so concurrent assignments are serialized exactly like on one node.
/// </summary>
public sealed class InMemoryRoutingStore : IRoutingSettingsStore, IAgentAvailabilityStore, IAutoAssignStore, IRoutingQueueStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly InMemoryOmnichannelStore _conversations;
    private readonly Dictionary<(OrganizationId OrganizationId, Guid AccountId), RoutingSettings> _settings = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid AccountId), List<RoutingAgent>> _agents = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid AccountId), List<CycleSlot>> _cycles = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid MemberId), AgentAvailability> _availability = [];
    private readonly TimeProvider _time;
    private readonly IIdentityAuditWriter? _audit;

    /// <summary>
    /// Initializes a new <see cref="InMemoryRoutingStore"/> and links it for visibility evaluation.
    /// Pass the same clock the services under test use; assignment timestamps are taken from it.
    /// </summary>
    public InMemoryRoutingStore(InMemoryOmnichannelStore conversations, TimeProvider time, IIdentityAuditWriter? audit = null)
    {
        _audit = audit;
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(time);
        _conversations = conversations;
        _time = time;
        conversations.Routing = this;
    }

    /// <summary>Double-only inspector (not a port member): returns a copy of the persisted cycle.</summary>
    public IReadOnlyList<CycleSlot> CycleOf(OrganizationId organizationId, Guid channelAccountId)
    {
        lock (_gate)
        {
            return _cycles.TryGetValue((organizationId, channelAccountId), out List<CycleSlot>? cycle) ? [.. cycle] : [];
        }
    }

    /// <summary>Returns the visibility mode of an inbox (used by the in-memory conversation store).</summary>
    public VisibilityMode VisibilityOf(OrganizationId organizationId, Guid channelAccountId)
    {
        lock (_gate)
        {
            return _settings.TryGetValue((organizationId, channelAccountId), out RoutingSettings? settings) ? settings.Visibility : VisibilityMode.All;
        }
    }

    public Task<RoutingSettings> GetSettingsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_settings.TryGetValue((organizationId, channelAccountId), out RoutingSettings? settings)
                ? settings
                : RoutingSettings.CreateDefault(channelAccountId));
        }
    }

    public Task<IReadOnlyList<RoutingAgent>> GetAgentsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<RoutingAgent> rows = _agents.TryGetValue((organizationId, channelAccountId), out List<RoutingAgent>? list)
                ? [.. list.OrderBy(static a => a.SortOrder).ThenBy(static a => a.MemberId)]
                : [];
            return Task.FromResult(rows);
        }
    }

    public Task<IReadOnlyList<Guid>> ListPoolMemberIdsAsync(OrganizationId organizationId, IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(channelAccountIds);
        lock (_gate)
        {
            SortedSet<Guid> ids = [];
            for (int i = 0; i < channelAccountIds.Count; i++)
            {
                if (_agents.TryGetValue((organizationId, channelAccountIds[i]), out List<RoutingAgent>? pool))
                {
                    for (int j = 0; j < pool.Count; j++)
                    {
                        _ = ids.Add(pool[j].MemberId);
                    }
                }
            }

            return Task.FromResult<IReadOnlyList<Guid>>([.. ids]);
        }
    }

    public Task<RoutingSettings?> SaveSettingsAsync(
        OrganizationId organizationId,
        RoutingSettings settings,
        IReadOnlyList<RoutingAgent> agents,
        bool resetCycle,
        MemberId updatedBy,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(agents);
        lock (_gate)
        {
            (OrganizationId, Guid) key = (organizationId, settings.ChannelAccountId);
            int version = _settings.TryGetValue(key, out RoutingSettings? existing) ? existing.Version + 1 : 1;
            RoutingSettings saved = settings with { Version = version };
            _settings[key] = saved;

            Dictionary<Guid, DateTimeOffset?> last = [];
            if (_agents.TryGetValue(key, out List<RoutingAgent>? previous))
            {
                foreach (RoutingAgent agent in previous)
                {
                    last[agent.MemberId] = agent.LastAssignedAt;
                }
            }

            _agents[key] = [.. agents.Select(a => a with { LastAssignedAt = last.GetValueOrDefault(a.MemberId) })];
            if (resetCycle)
            {
                _ = _cycles.Remove(key);
            }
            else if (_cycles.TryGetValue(key, out List<CycleSlot>? cycle))
            {
                _ = cycle.RemoveAll(c => !agents.Any(a => a.MemberId == c.MemberId));
            }

            return Task.FromResult<RoutingSettings?>(saved);
        }
    }

    public Task ResetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _ = _cycles.Remove((organizationId, channelAccountId));
        }

        return Task.CompletedTask;
    }

    public Task<AgentAvailability> GetAvailabilityAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_availability.GetValueOrDefault((organizationId, memberId.Value), AgentAvailability.Available));
        }
    }

    public Task SetAvailabilityAsync(
        OrganizationId organizationId,
        MemberId memberId,
        AgentAvailability availability,
        MemberId updatedBy,
        AuditLogEntry? audit = null,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (audit is not null && _availability.GetValueOrDefault((organizationId, memberId.Value), AgentAvailability.Available) != availability)
            {
                _ = _audit?.AppendAsync(organizationId, audit, ct);
            }

            _availability[(organizationId, memberId.Value)] = availability;
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AgentStatus>> ListAvailabilityAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<AgentStatus> rows =
            [
                .. _availability.Where(p => p.Key.OrganizationId == organizationId).Select(static p => new AgentStatus(p.Key.MemberId, p.Value)),
            ];
            return Task.FromResult(rows);
        }
    }

    public Task<IReadOnlyList<AgentLoad>> GetLoadsAsync(OrganizationId organizationId, IReadOnlyList<Guid> memberIds, CancellationToken ct = default)
    {
        IReadOnlyList<ConversationRecord> conversations = _conversations.SnapshotConversations(organizationId);
        IReadOnlyList<AgentLoad> rows =
        [
            .. memberIds.Select(id =>
            {
                ConversationRecord[] mine = [.. conversations.Where(c => c.Kind == ChannelConversationKind.Direct && c.AssigneeMemberIds.Contains(id))];
                return new AgentLoad(id, mine.Count(static c => c.WaitingSince is not null));
            }),
        ];
        return Task.FromResult(rows);
    }

    /// <summary>The request the last <see cref="TryAutoAssignAsync"/> call was given.</summary>
    public AutoAssignRequest? LastAutoAssignRequest { get; private set; }

    public Task<AutoAssignResult> TryAutoAssignAsync(OrganizationId organizationId, Guid conversationId, AutoAssignRequest request, CancellationToken ct = default)
    {
        this.LastAutoAssignRequest = request;
        return Task.FromResult(this.Assign(organizationId, conversationId, request, escalate: false));
    }

    public Task<AutoAssignResult> TryEscalateAsync(OrganizationId organizationId, Guid conversationId, AutoAssignRequest request, CancellationToken ct = default)
        => Task.FromResult(this.Assign(organizationId, conversationId, request, escalate: true));

    public Task<IReadOnlyList<QueuedConversation>> ListQueuedConversationsAsync(OrganizationId organizationId, Guid channelAccountId, int limit, CancellationToken ct = default)
    {
        IReadOnlyList<QueuedConversation> rows =
        [
            .. _conversations.SnapshotConversations(organizationId)
                .Where(c => c.ChannelAccountId == channelAccountId
                    && c.State == ConversationState.Open
                    && c.AssigneeMemberIds.Count == 0
                    && c.WaitingSince is not null)
                .OrderBy(static c => c.WaitingSince)
                .Take(limit)
                .Select(static c => new QueuedConversation(c.Id, c.ChannelAccountId, c.WaitingSince)),
        ];
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<Guid>> ListAutoRoutedAccountsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<Guid> rows =
            [
                .. _settings.Where(p => p.Key.OrganizationId == organizationId && p.Value.Mode is RoutingMode.RoundRobin or RoutingMode.LoadBalanced)
                    .Select(static p => p.Key.AccountId),
            ];
            return Task.FromResult(rows);
        }
    }

    public Task<IReadOnlyList<EscalationCandidate>> ListEscalationCandidatesAsync(OrganizationId organizationId, DateTimeOffset now, int limit, CancellationToken ct = default)
    {
        IReadOnlyDictionary<(OrganizationId OrganizationId, Guid ConversationId, MemberId MemberId), long> reads = _conversations.ReadsSnapshot();
        List<EscalationCandidate> rows = [];
        foreach (ConversationRecord c in _conversations.SnapshotConversations(organizationId).OrderBy(static c => c.WaitingSince))
        {
            RoutingSettings settings = this.GetSettingsAsync(organizationId, c.ChannelAccountId, ct).GetAwaiter().GetResult();
            if (settings.EscalateUnreadAfterMinutes <= 0
                || c.State != ConversationState.Open
                || c.AssigneeMemberIds.Count == 0
                || c.WaitingSince is null
                || c.EscalationCount >= settings.EscalationMaxExtraAgents
                || c.WaitingSince.Value > now.AddMinutes(-settings.EscalateUnreadAfterMinutes))
            {
                continue;
            }

            bool read = c.AssigneeMemberIds.Any(a => reads.TryGetValue((organizationId, c.Id, new MemberId(a)), out long seq) && seq >= c.LastInboundSeq());
            if (!read)
            {
                rows.Add(new EscalationCandidate(c.Id, c.ChannelAccountId, c.EscalationCount, c.AssigneeMemberIds));
            }
        }

        return Task.FromResult<IReadOnlyList<EscalationCandidate>>([.. rows.Take(limit)]);
    }

    private AutoAssignResult Assign(OrganizationId organizationId, Guid conversationId, AutoAssignRequest request, bool escalate)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            ConversationRecord? conversation = _conversations.WithLock(all => all.GetValueOrDefault((organizationId, conversationId)));
            if (conversation is null
                || conversation.State != ConversationState.Open
                || (escalate ? conversation.AssigneeMemberIds.Count == 0 : conversation.AssigneeMemberIds.Count > 0))
            {
                return new AutoAssignResult(null);
            }

            (OrganizationId, Guid) key = (organizationId, conversation.ChannelAccountId);
            List<Guid> candidates = [.. request.Candidates.Where(c => !conversation.AssigneeMemberIds.Contains(c)).Distinct()];

            Guid? chosen = null;
            if (request.StickyMemberId is { } sticky && !escalate && !conversation.AssigneeMemberIds.Contains(sticky))
            {
                chosen = sticky;
            }
            else if (candidates.Count > 0)
            {
                chosen = this.Pick(organizationId, key, request, candidates);
            }

            if (chosen is not { } member)
            {
                return new AutoAssignResult(null);
            }

            DateTimeOffset now = _time.GetUtcNow();
            _ = _conversations.WithLock(all =>
            {
                ConversationRecord current = all[(organizationId, conversationId)];
                all[(organizationId, conversationId)] = escalate
                    ? current with { AssigneeMemberIds = [.. current.AssigneeMemberIds, member], EscalationCount = current.EscalationCount + 1 }
                    : current with { AssigneeMemberIds = [member], PreviousAssigneeMemberIds = [member], EscalationCount = 0 };
                return true;
            });

            if (_agents.TryGetValue(key, out List<RoutingAgent>? pool))
            {
                int index = pool.FindIndex(a => a.MemberId == member);
                if (index >= 0)
                {
                    pool[index] = pool[index] with { LastAssignedAt = now };
                }
            }

            return new AutoAssignResult(member);
        }
    }

    private Guid? Pick(OrganizationId organizationId, (OrganizationId, Guid) key, AutoAssignRequest request, List<Guid> candidates)
    {
        IReadOnlyList<AgentLoad> loads = this.GetLoadsAsync(organizationId, candidates).GetAwaiter().GetResult();
        List<RoutingAgent> pool = _agents.TryGetValue(key, out List<RoutingAgent>? agents) ? agents : [];
        if (request.Mode == RoutingMode.LoadBalanced)
        {
            return AutoAssignPicker.PickLeastLoaded(candidates, loads, pool, request.MaxUnrepliedPerAgent);
        }

        List<Guid> eligible = RoutingEligibility.FilterUnderUnrepliedCap(candidates, loads, request.MaxUnrepliedPerAgent);
        if (eligible.Count == 0)
        {
            return null;
        }

        if (!_cycles.TryGetValue(key, out List<CycleSlot>? cycle))
        {
            cycle = [];
            _cycles[key] = cycle;
        }

        Guid? pick = WeightedCycle.Pick(cycle, eligible);
        if (pick is null)
        {
            cycle.Clear();
            cycle.AddRange(WeightedCycle.Refill(pool, request.ShuffleEachCycle));
            pick = WeightedCycle.Pick(cycle, eligible);
        }

        if (pick is { } chosen)
        {
            int index = cycle.FindIndex(c => c.MemberId == chosen);
            cycle[index] = cycle[index] with { Remaining = cycle[index].Remaining - 1 };
        }

        return pick;
    }
}

internal static class ConversationRecordExtensions
{
    // The in-memory model has no per-direction index; the head sequence is a safe upper bound for "read everything".
    public static long LastInboundSeq(this ConversationRecord conversation) => conversation.LastSeq;
}
