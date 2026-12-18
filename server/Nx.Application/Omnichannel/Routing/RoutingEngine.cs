// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>
/// Automatic distribution engine: weighted round-robin and load-based assignment, queue draining and escalation.
/// Used by the inbound pipeline, the availability service and the background routing worker.
/// </summary>
public sealed class RoutingEngine : IRoutingEngine
{
    private const int DrainBatchSize = 100;
    private const int EscalationBatchSize = 100;

    private readonly IConversationStore _conversations;
    private readonly IRoutingSettingsStore _settings;
    private readonly IAgentAvailabilityStore _availability;
    private readonly IAutoAssignStore _autoAssign;
    private readonly IRoutingQueueStore _queue;
    private readonly IMemberDirectoryReader _members;
    private readonly IAgentPresence _presence;
    private readonly RoutingEventPublisher _events;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoutingEngine"/>.</summary>
    public RoutingEngine(
        IConversationStore conversations,
        IRoutingSettingsStore settings,
        IAgentAvailabilityStore availability,
        IAutoAssignStore autoAssign,
        IRoutingQueueStore queue,
        IMemberDirectoryReader members,
        IAgentPresence presence,
        RoutingEventPublisher events,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(availability);
        ArgumentNullException.ThrowIfNull(autoAssign);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(presence);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _conversations = conversations;
        _settings = settings;
        _availability = availability;
        _autoAssign = autoAssign;
        _queue = queue;
        _members = members;
        _presence = presence;
        _events = events;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<MemberId?> RouteConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        ConversationRecord? conversation = await _conversations.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null
            || conversation.State != ConversationState.Open
            || conversation.AssigneeMemberIds.Count > 0)
        {
            return null;
        }

        RoutingSettings settings = await _settings.GetSettingsAsync(organizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (settings.Mode is not (RoutingMode.RoundRobin or RoutingMode.LoadBalanced))
        {
            return null;
        }

        IReadOnlyList<RoutingAgent> pool = await _settings.GetAgentsAsync(organizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (pool.Count == 0)
        {
            return null;
        }

        DateTimeOffset now = _time.GetUtcNow();
        bool onlineOnly = settings.OnlinePolicy == OnlinePolicy.OnlineOnly;
        if (settings.UseWorkingHours && !WorkingHoursCalculator.IsWithin(now, settings.UtcOffsetMinutes, settings.WorkingDays))
        {
            switch (settings.OffHoursPolicy)
            {
                case OffHoursPolicy.Queue:
                    return null;
                case OffHoursPolicy.OnlineOnly:
                    onlineOnly = true;
                    break;
                case OffHoursPolicy.AssignAnyway:
                default:
                    break;
            }
        }

        Dictionary<Guid, AgentAvailability> statuses = await this.LoadStatusesAsync(organizationId, ct).ConfigureAwait(false);
        Guid? sticky = null;
        if (settings.KeepReturningCustomerAgent)
        {
            sticky = await this.FindStickyAsync(organizationId, conversation, pool, statuses, ct).ConfigureAwait(false);
        }

        List<Guid> candidates = await this.BuildCandidatesAsync(
            organizationId,
            pool,
            statuses,
            settings,
            onlineOnly,
            excluded: [],
            ct).ConfigureAwait(false);
        if (candidates.Count == 0 && sticky is null)
        {
            return null;
        }

        AutoAssignResult result = await _autoAssign
            .TryAutoAssignAsync(organizationId, conversationId, BuildRequest(settings, candidates, sticky), ct)
            .ConfigureAwait(false);
        if (result.AssignedMemberId is not { } assigned)
        {
            return null;
        }

        _logger.ConversationRouted(organizationId.Value, conversationId, assigned);
        await _events.PublishConversationChangedAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        return new MemberId(assigned);
    }

    /// <inheritdoc />
    public async Task<int> DrainQueueAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        IReadOnlyList<Guid> accounts = await _queue.ListAutoRoutedAccountsAsync(organizationId, ct).ConfigureAwait(false);
        int assigned = 0;
        for (int i = 0; i < accounts.Count; i++)
        {
            IReadOnlyList<QueuedConversation> queued = await _queue
                .ListQueuedConversationsAsync(organizationId, accounts[i], DrainBatchSize, ct)
                .ConfigureAwait(false);
            for (int j = 0; j < queued.Count; j++)
            {
                ct.ThrowIfCancellationRequested();
                MemberId? member = await this.RouteConversationAsync(organizationId, queued[j].ConversationId, ct).ConfigureAwait(false);
                if (member is not null)
                {
                    assigned++;
                }
            }
        }

        return assigned;
    }

    /// <inheritdoc />
    public async Task<int> EscalateAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        IReadOnlyList<EscalationCandidate> candidates = await _queue
            .ListEscalationCandidatesAsync(organizationId, _time.GetUtcNow(), EscalationBatchSize, ct)
            .ConfigureAwait(false);
        int escalated = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            EscalationCandidate candidate = candidates[i];
            ConversationRecord? conversation = await _conversations
                .GetConversationAsync(organizationId, candidate.ConversationId, ct)
                .ConfigureAwait(false);
            if (conversation is null || conversation.State != ConversationState.Open || conversation.AssigneeMemberIds.Count == 0)
            {
                continue;
            }

            RoutingSettings settings = await _settings.GetSettingsAsync(organizationId, candidate.ChannelAccountId, ct).ConfigureAwait(false);
            IReadOnlyList<RoutingAgent> pool = await _settings.GetAgentsAsync(organizationId, candidate.ChannelAccountId, ct).ConfigureAwait(false);
            if (pool.Count == 0)
            {
                continue;
            }

            Dictionary<Guid, AgentAvailability> statuses = await this.LoadStatusesAsync(organizationId, ct).ConfigureAwait(false);
            List<Guid> eligible = await this.BuildCandidatesAsync(
                organizationId,
                pool,
                statuses,
                settings,
                settings.OnlinePolicy == OnlinePolicy.OnlineOnly,
                conversation.AssigneeMemberIds,
                ct).ConfigureAwait(false);
            if (eligible.Count == 0)
            {
                continue;
            }

            AutoAssignRequest request = new()
            {
                Mode = settings.Mode == RoutingMode.LoadBalanced ? RoutingMode.LoadBalanced : RoutingMode.RoundRobin,
                Candidates = eligible,
                MaxUnrepliedPerAgent = settings.MaxUnrepliedPerAgent,
                ShuffleEachCycle = settings.ShuffleEachCycle,
            };
            AutoAssignResult result = await _autoAssign
                .TryEscalateAsync(organizationId, candidate.ConversationId, request, ct)
                .ConfigureAwait(false);
            if (result.AssignedMemberId is { } extra)
            {
                escalated++;
                _logger.ConversationEscalated(organizationId.Value, candidate.ConversationId, extra);
                await _events.PublishConversationChangedAsync(organizationId, candidate.ConversationId, ct).ConfigureAwait(false);
            }
        }

        _logger.RoutingPass(organizationId.Value, 0, escalated);
        return escalated;
    }

    private static AutoAssignRequest BuildRequest(RoutingSettings settings, List<Guid> candidates, Guid? sticky)
        => new()
        {
            Mode = settings.Mode,
            Candidates = candidates,
            MaxUnrepliedPerAgent = settings.MaxUnrepliedPerAgent,
            ShuffleEachCycle = settings.ShuffleEachCycle,
            StickyMemberId = sticky,
        };

    private static bool Contains(IReadOnlyList<Guid> ids, Guid id)
    {
        for (int i = 0; i < ids.Count; i++)
        {
            if (ids[i] == id)
            {
                return true;
            }
        }

        return false;
    }

    private async Task<Dictionary<Guid, AgentAvailability>> LoadStatusesAsync(OrganizationId organizationId, CancellationToken ct)
    {
        IReadOnlyList<AgentStatus> rows = await _availability.ListAvailabilityAsync(organizationId, ct).ConfigureAwait(false);
        Dictionary<Guid, AgentAvailability> statuses = [];
        for (int i = 0; i < rows.Count; i++)
        {
            statuses[rows[i].MemberId] = rows[i].Availability;
        }

        return statuses;
    }

    private async Task<Guid?> FindStickyAsync(
        OrganizationId organizationId,
        ConversationRecord conversation,
        IReadOnlyList<RoutingAgent> pool,
        Dictionary<Guid, AgentAvailability> statuses,
        CancellationToken ct)
    {
        for (int i = 0; i < conversation.PreviousAssigneeMemberIds.Count; i++)
        {
            Guid previous = conversation.PreviousAssigneeMemberIds[i];
            bool inPool = false;
            for (int j = 0; j < pool.Count; j++)
            {
                if (pool[j].MemberId == previous)
                {
                    inPool = true;
                    break;
                }
            }

            if (!inPool || (statuses.TryGetValue(previous, out AgentAvailability status) && status == AgentAvailability.Locked))
            {
                continue;
            }

            MemberRecord? member = await _members.GetMemberAsync(organizationId, new MemberId(previous), ct).ConfigureAwait(false);
            if (member is not null && member.Status == MemberStatus.Active)
            {
                return previous;
            }
        }

        return null;
    }

    private async Task<List<Guid>> BuildCandidatesAsync(
        OrganizationId organizationId,
        IReadOnlyList<RoutingAgent> pool,
        Dictionary<Guid, AgentAvailability> statuses,
        RoutingSettings settings,
        bool onlineOnly,
        IReadOnlyList<Guid> excluded,
        CancellationToken ct)
    {
        List<RoutingAgent> ordered = [.. pool];
        ordered.Sort(static (a, b) =>
        {
            int byOrder = a.SortOrder.CompareTo(b.SortOrder);
            return byOrder != 0 ? byOrder : a.MemberId.CompareTo(b.MemberId);
        });

        List<Guid> available = [];
        for (int i = 0; i < ordered.Count; i++)
        {
            Guid id = ordered[i].MemberId;
            if (Contains(excluded, id))
            {
                continue;
            }

            AgentAvailability status = statuses.TryGetValue(id, out AgentAvailability found) ? found : AgentAvailability.Available;
            if (status != AgentAvailability.Available)
            {
                continue;
            }

            MemberRecord? member = await _members.GetMemberAsync(organizationId, new MemberId(id), ct).ConfigureAwait(false);
            if (member is null || member.Status != MemberStatus.Active)
            {
                continue;
            }

            available.Add(id);
        }

        if (available.Count == 0)
        {
            return available;
        }

        List<Guid> underCap = available;
        if (settings.MaxUnrepliedPerAgent > 0)
        {
            IReadOnlyList<AgentLoad> loads = await _availability.GetLoadsAsync(organizationId, available, ct).ConfigureAwait(false);
            Dictionary<Guid, int> unreplied = [];
            for (int i = 0; i < loads.Count; i++)
            {
                unreplied[loads[i].MemberId] = loads[i].Unreplied;
            }

            underCap = [];
            for (int i = 0; i < available.Count; i++)
            {
                if (!unreplied.TryGetValue(available[i], out int count) || count < settings.MaxUnrepliedPerAgent)
                {
                    underCap.Add(available[i]);
                }
            }
        }

        if (onlineOnly || settings.OnlinePolicy == OnlinePolicy.PreferOnline)
        {
            List<Guid> online = [];
            for (int i = 0; i < underCap.Count; i++)
            {
                if (_presence.IsOnline(organizationId, new MemberId(underCap[i])))
                {
                    online.Add(underCap[i]);
                }
            }

            if (onlineOnly || online.Count > 0)
            {
                return online;
            }
        }

        return underCap;
    }
}
