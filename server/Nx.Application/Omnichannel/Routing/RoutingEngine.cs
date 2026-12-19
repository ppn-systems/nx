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
    public Task<MemberId?> RouteConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
        => this.RouteInPassAsync(new RoutingPass(organizationId), conversationId, ct);

    /// <inheritdoc />
    public async Task<int> DrainQueueAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        RoutingPass pass = new(organizationId);
        IReadOnlyList<Guid> accounts = await _queue.ListAutoRoutedAccountsAsync(organizationId, ct).ConfigureAwait(false);
        int assigned = 0;
        for (int i = 0; i < accounts.Count; i++)
        {
            IReadOnlyList<QueuedConversation> queued = await _queue
                .ListQueuedConversationsAsync(organizationId, accounts[i], DrainBatchSize, ct)
                .ConfigureAwait(false);
            if (queued.Count == 0)
            {
                continue;
            }

            AccountRouting account = pass.Account(accounts[i]);
            RoutingSettings settings = await this.GetSettingsAsync(pass, account, ct).ConfigureAwait(false);
            if (settings.Mode is not (RoutingMode.RoundRobin or RoutingMode.LoadBalanced)
                || (await this.GetPoolAsync(pass, account, ct).ConfigureAwait(false)).Count == 0)
            {
                continue;
            }

            for (int j = 0; j < queued.Count; j++)
            {
                ct.ThrowIfCancellationRequested();
                if (this.CannotRouteNow(pass, account, settings, _time.GetUtcNow()))
                {
                    continue;
                }

                MemberId? member = await this.RouteInPassAsync(pass, queued[j].ConversationId, ct).ConfigureAwait(false);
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
        RoutingPass pass = new(organizationId);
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

            AccountRouting account = pass.Account(candidate.ChannelAccountId);
            RoutingSettings settings = await this.GetSettingsAsync(pass, account, ct).ConfigureAwait(false);
            if ((await this.GetPoolAsync(pass, account, ct).ConfigureAwait(false)).Count == 0)
            {
                continue;
            }

            await this.EnsureEligibleAsync(pass, account, settings, ct).ConfigureAwait(false);
            HashSet<Guid> current = [.. conversation.AssigneeMemberIds];
            List<Guid> eligible = await this
                .ApplyLoadAndPresenceAsync(organizationId, account.Available.FindAll(id => !current.Contains(id)), settings, settings.OnlinePolicy == OnlinePolicy.OnlineOnly, ct)
                .ConfigureAwait(false);
            if (eligible.Count == 0)
            {
                continue;
            }

            AutoAssignRequest request = BuildRequest(settings, eligible, null) with
            {
                Mode = settings.Mode == RoutingMode.LoadBalanced ? RoutingMode.LoadBalanced : RoutingMode.RoundRobin,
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

    private async Task<MemberId?> RouteInPassAsync(RoutingPass pass, Guid conversationId, CancellationToken ct)
    {
        OrganizationId organizationId = pass.OrganizationId;
        ConversationRecord? conversation = await _conversations.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null
            || conversation.State != ConversationState.Open
            || conversation.AssigneeMemberIds.Count > 0)
        {
            return null;
        }

        AccountRouting account = pass.Account(conversation.ChannelAccountId);
        RoutingSettings settings = await this.GetSettingsAsync(pass, account, ct).ConfigureAwait(false);
        if (settings.Mode is not (RoutingMode.RoundRobin or RoutingMode.LoadBalanced)
            || (await this.GetPoolAsync(pass, account, ct).ConfigureAwait(false)).Count == 0)
        {
            return null;
        }

        // Evaluated per conversation with a fresh clock reading: working hours can end in the middle of a pass.
        if (!TryResolveOnlineOnly(settings, _time.GetUtcNow(), out bool onlineOnly))
        {
            return null;
        }

        await this.EnsureEligibleAsync(pass, account, settings, ct).ConfigureAwait(false);
        Guid? sticky = null; // StickyEligible stays empty unless the account keeps returning customers with their agent.
        for (int i = 0; i < conversation.PreviousAssigneeMemberIds.Count && sticky is null; i++)
        {
            sticky = account.StickyEligible.Contains(conversation.PreviousAssigneeMemberIds[i]) ? conversation.PreviousAssigneeMemberIds[i] : null;
        }

        List<Guid> candidates = await this
            .ApplyLoadAndPresenceAsync(organizationId, account.Available, settings, onlineOnly, ct)
            .ConfigureAwait(false);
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

    // True only when every queued conversation of the account fails identically right now: off-hours with the Queue policy, or (no
    // sticky agent is possible and (nobody is available, or only online agents count and none of the available agents is online)).
    private bool CannotRouteNow(RoutingPass pass, AccountRouting account, RoutingSettings settings, DateTimeOffset now)
    {
        if (!TryResolveOnlineOnly(settings, now, out bool onlineOnly))
        {
            return true;
        }

        if (!account.EligibleLoaded)
        {
            return false;
        }

        bool stickyPossible = settings.KeepReturningCustomerAgent && account.StickyEligible.Count > 0;
        return !stickyPossible && (account.Available.Count == 0 || (onlineOnly && !this.AnyOnline(pass.OrganizationId, account.Available)));
    }

    private static bool TryResolveOnlineOnly(RoutingSettings settings, DateTimeOffset now, out bool onlineOnly)
    {
        onlineOnly = settings.OnlinePolicy == OnlinePolicy.OnlineOnly;
        if (settings.UseWorkingHours && !WorkingHoursCalculator.IsWithin(now, settings.UtcOffsetMinutes, settings.WorkingDays))
        {
            if (settings.OffHoursPolicy == OffHoursPolicy.Queue)
            {
                return false;
            }

            onlineOnly |= settings.OffHoursPolicy == OffHoursPolicy.OnlineOnly;
        }

        return true;
    }

    private bool AnyOnline(OrganizationId organizationId, List<Guid> ids)
    {
        for (int i = 0; i < ids.Count; i++)
        {
            if (_presence.IsOnline(organizationId, new MemberId(ids[i])))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<RoutingSettings> GetSettingsAsync(RoutingPass pass, AccountRouting account, CancellationToken ct)
        => account.Settings ??= await _settings.GetSettingsAsync(pass.OrganizationId, account.ChannelAccountId, ct).ConfigureAwait(false);

    private async Task<IReadOnlyList<RoutingAgent>> GetPoolAsync(RoutingPass pass, AccountRouting account, CancellationToken ct)
        => account.Pool ??= await _settings.GetAgentsAsync(pass.OrganizationId, account.ChannelAccountId, ct).ConfigureAwait(false);

    // Stage 2: only invariant data of the pass (pool order, availability, member status). Loads and presence stay per conversation.
    private async Task EnsureEligibleAsync(RoutingPass pass, AccountRouting account, RoutingSettings settings, CancellationToken ct)
    {
        if (account.EligibleLoaded)
        {
            return;
        }

        pass.Statuses ??= await this.LoadStatusesAsync(pass.OrganizationId, ct).ConfigureAwait(false);
        List<RoutingAgent> ordered = [.. account.Pool!];
        ordered.Sort(static (a, b) =>
        {
            int byOrder = a.SortOrder.CompareTo(b.SortOrder);
            return byOrder != 0 ? byOrder : a.MemberId.CompareTo(b.MemberId);
        });

        bool keep = settings.KeepReturningCustomerAgent;
        List<MemberId> lookup = [];
        for (int i = 0; i < ordered.Count; i++)
        {
            AgentAvailability status = StatusOf(pass, ordered[i].MemberId);
            if (status == AgentAvailability.Available || (keep && status != AgentAvailability.Locked))
            {
                lookup.Add(new MemberId(ordered[i].MemberId));
            }
        }

        IReadOnlyDictionary<MemberId, MemberStatus> memberStatuses = lookup.Count == 0
            ? new Dictionary<MemberId, MemberStatus>()
            : await _members.GetMemberStatusesAsync(pass.OrganizationId, lookup, ct).ConfigureAwait(false);

        account.Available = [];
        account.StickyEligible = [];
        for (int i = 0; i < ordered.Count; i++)
        {
            Guid id = ordered[i].MemberId;
            if (!memberStatuses.TryGetValue(new MemberId(id), out MemberStatus member) || member != MemberStatus.Active)
            {
                continue;
            }

            AgentAvailability status = StatusOf(pass, id);
            if (status == AgentAvailability.Available)
            {
                account.Available.Add(id);
            }

            if (keep && status != AgentAvailability.Locked)
            {
                _ = account.StickyEligible.Add(id);
            }
        }

        account.EligibleLoaded = true;
    }

    private static AgentAvailability StatusOf(RoutingPass pass, Guid memberId)
        => pass.Statuses!.TryGetValue(memberId, out AgentAvailability found) ? found : AgentAvailability.Available;

    // The unchanged tail of the former candidate builder: the cap is read per call, then the presence step.
    private async Task<List<Guid>> ApplyLoadAndPresenceAsync(
        OrganizationId organizationId,
        List<Guid> available,
        RoutingSettings settings,
        bool onlineOnly,
        CancellationToken ct)
    {
        if (available.Count == 0 || (onlineOnly && !this.AnyOnline(organizationId, available)))
        {
            return [];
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

    private sealed class RoutingPass(OrganizationId organizationId)
    {
        private readonly Dictionary<Guid, AccountRouting> _accounts = [];

        public OrganizationId OrganizationId { get; } = organizationId;

        public Dictionary<Guid, AgentAvailability>? Statuses { get; set; }

        public AccountRouting Account(Guid channelAccountId)
        {
            return _accounts.TryGetValue(channelAccountId, out AccountRouting? account)
                ? account
                : _accounts[channelAccountId] = new AccountRouting(channelAccountId);
        }
    }

    private sealed class AccountRouting(Guid channelAccountId)
    {
        public Guid ChannelAccountId { get; } = channelAccountId;

        public RoutingSettings? Settings { get; set; }

        public IReadOnlyList<RoutingAgent>? Pool { get; set; }

        public bool EligibleLoaded { get; set; }

        public List<Guid> Available { get; set; } = [];

        public HashSet<Guid> StickyEligible { get; set; } = [];
    }
}
