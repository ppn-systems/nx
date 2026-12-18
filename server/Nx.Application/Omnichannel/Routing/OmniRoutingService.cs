// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>
/// Omnichannel auto-distribution service: routing settings, agent availability, self-claim, weighted round-robin
/// and load-based assignment, queue draining and escalation. Permissions are re-checked for every request.
/// </summary>
public sealed class OmniRoutingService : IOmniRoutingService
{
    private const int MaxAgents = 200;
    private const int MaxWeight = 100;
    private const int DrainBatchSize = 100;
    private const int EscalationBatchSize = 100;
    private const int MaxEscalationMinutes = 7 * 24 * 60;
    private const int MaxEscalationAgents = 10;

    private readonly IChannelAccountStore _accounts;
    private readonly IConversationStore _conversations;
    private readonly IOmniRoutingStore _routing;
    private readonly IMemberDirectoryReader _members;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly IOmniPresence _presence;
    private readonly TimeProvider _time;
    private readonly ILogger<OmniRoutingService> _logger;

    /// <summary>Initializes a new <see cref="OmniRoutingService"/>.</summary>
    public OmniRoutingService(
        IChannelAccountStore accounts,
        IConversationStore conversations,
        IOmniRoutingStore routing,
        IMemberDirectoryReader members,
        IOmnichannelRealtimeNotifier realtime,
        IOmniPresence presence,
        TimeProvider time,
        ILogger<OmniRoutingService> logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(presence);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _accounts = accounts;
        _conversations = conversations;
        _routing = routing;
        _members = members;
        _realtime = realtime;
        _presence = presence;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<OmniRoutingSettingsResult> GetSettingsAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new OmniRoutingSettingsResult(gate, RoutingSettings.CreateDefault(channelAccountId), []);
        }

        ChannelAccountRecord? account = channelAccountId == Guid.Empty
            ? null
            : await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return new OmniRoutingSettingsResult(OpStatus.NotFound, RoutingSettings.CreateDefault(channelAccountId), []);
        }

        RoutingSettings settings = await _routing.GetSettingsAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        IReadOnlyList<RoutingAgent> agents = await _routing.GetAgentsAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        return new OmniRoutingSettingsResult(OpStatus.Ok, settings, agents);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetSettingsAsync(RequestContext context, SetOmniRoutingSettingsCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        OpStatus validation = Validate(command);
        if (validation != OpStatus.Ok)
        {
            return validation;
        }

        List<MemberId> candidates = new(command.Agents.Count);
        for (int i = 0; i < command.Agents.Count; i++)
        {
            candidates.Add(new MemberId(command.Agents[i].MemberId));
        }

        (OpStatus memberStatus, _) = await OrganizationMemberValidator
            .ValidateTargetMembersAsync(_members, context.OrganizationId, candidates, true, ct)
            .ConfigureAwait(false);
        if (memberStatus != OpStatus.Ok)
        {
            return memberStatus == OpStatus.Forbidden ? OpStatus.Invalid : memberStatus;
        }

        RoutingSettings? saved = await _routing
            .SaveSettingsAsync(context.OrganizationId, command.Settings, command.Agents, command.ApplyNewWeightsNow, context.MemberId, ct)
            .ConfigureAwait(false);
        if (saved is null)
        {
            return OpStatus.NotFound;
        }

        await this.PublishSettingsChangedAsync(context.OrganizationId, command.Settings.ChannelAccountId, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ResetCycleAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        ChannelAccountRecord? account = channelAccountId == Guid.Empty
            ? null
            : await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return OpStatus.NotFound;
        }

        await _routing.ResetCycleAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        await this.PublishSettingsChangedAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OmniAgentAvailabilityResult> ListAvailabilityAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new OmniAgentAvailabilityResult(gate, []);
        }

        HashSet<Guid> memberIds = [context.MemberId.Value];
        IReadOnlyList<ChannelAccountRecord> accounts = await _accounts.ListChannelAccountsAsync(context.OrganizationId, ct).ConfigureAwait(false);
        for (int i = 0; i < accounts.Count; i++)
        {
            IReadOnlyList<RoutingAgent> pool = await _routing.GetAgentsAsync(context.OrganizationId, accounts[i].Id, ct).ConfigureAwait(false);
            for (int j = 0; j < pool.Count; j++)
            {
                _ = memberIds.Add(pool[j].MemberId);
            }
        }

        IReadOnlyList<AgentStatus> statuses = await _routing.ListAvailabilityAsync(context.OrganizationId, ct).ConfigureAwait(false);
        Dictionary<Guid, AgentAvailability> byMember = [];
        for (int i = 0; i < statuses.Count; i++)
        {
            byMember[statuses[i].MemberId] = statuses[i].Availability;
            _ = memberIds.Add(statuses[i].MemberId);
        }

        List<Guid> ordered = [.. memberIds];
        ordered.Sort();
        IReadOnlyList<AgentLoad> loads = await _routing.GetLoadsAsync(context.OrganizationId, ordered, ct).ConfigureAwait(false);
        Dictionary<Guid, AgentLoad> loadByMember = [];
        for (int i = 0; i < loads.Count; i++)
        {
            loadByMember[loads[i].MemberId] = loads[i];
        }

        List<OmniAgentAvailabilityRow> rows = new(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            rows.Add(this.BuildRow(context.OrganizationId, ordered[i], byMember, loadByMember));
        }

        return new OmniAgentAvailabilityResult(OpStatus.Ok, rows);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetAvailabilityAsync(
        RequestContext context,
        Guid memberId,
        AgentAvailability availability,
        CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (!Enum.IsDefined(availability))
        {
            return OpStatus.Invalid;
        }

        MemberId target = memberId == Guid.Empty ? context.MemberId : new MemberId(memberId);
        bool isSelf = target == context.MemberId;
        bool mayManage = context.Permissions.HasPermission(Permissions.OmnichannelChannelAccountManage);

        if (!isSelf || availability == AgentAvailability.Locked)
        {
            if (!mayManage)
            {
                return OpStatus.Forbidden;
            }
        }

        if (isSelf && !mayManage)
        {
            AgentAvailability current = await _routing.GetAvailabilityAsync(context.OrganizationId, target, ct).ConfigureAwait(false);
            if (current == AgentAvailability.Locked)
            {
                return OpStatus.Forbidden;
            }
        }

        if (!isSelf)
        {
            MemberRecord? member = await _members.GetMemberAsync(context.OrganizationId, target, ct).ConfigureAwait(false);
            if (member is null || member.Status != MemberStatus.Active)
            {
                return OpStatus.NotFound;
            }
        }

        await _routing.SetAvailabilityAsync(context.OrganizationId, target, availability, context.MemberId, ct).ConfigureAwait(false);

        IReadOnlyList<AgentLoad> loads = await _routing.GetLoadsAsync(context.OrganizationId, [target.Value], ct).ConfigureAwait(false);
        Dictionary<Guid, AgentAvailability> statuses = new() { [target.Value] = availability };
        Dictionary<Guid, AgentLoad> loadByMember = [];
        for (int i = 0; i < loads.Count; i++)
        {
            loadByMember[loads[i].MemberId] = loads[i];
        }

        await this.PublishAvailabilityChangedAsync(
            context.OrganizationId,
            this.BuildRow(context.OrganizationId, target.Value, statuses, loadByMember),
            ct).ConfigureAwait(false);

        // An agent coming back may unblock queued conversations.
        if (availability == AgentAvailability.Available)
        {
            _ = await this.DrainQueueAsync(context.OrganizationId, ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> TakeConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty)
        {
            return OpStatus.Invalid;
        }

        OmniConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null)
        {
            return OpStatus.NotFound;
        }

        bool mayAssign = context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign);
        if (!await this.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        if (Contains(conversation.AssigneeMemberIds, context.MemberId.Value))
        {
            return OpStatus.Ok;
        }

        if (conversation.AssigneeMemberIds.Count > 0)
        {
            if (!mayAssign)
            {
                return OpStatus.Forbidden;
            }

            bool replaced = await _conversations
                .SetConversationAssigneesAsync(context.OrganizationId, conversationId, [context.MemberId.Value], ct)
                .ConfigureAwait(false);
            if (!replaced)
            {
                return OpStatus.NotFound;
            }

            await this.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }

        OpStatus claimed = await OmniClaim.TryClaimAsync(_conversations, _routing, context.OrganizationId, conversation, context.MemberId, ct).ConfigureAwait(false);
        if (claimed == OpStatus.Ok)
        {
            await this.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        }

        return claimed;
    }

    /// <inheritdoc />
    public async Task<MemberId?> RouteConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        OmniConversationRecord? conversation = await _conversations.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null
            || conversation.State != ConversationState.Open
            || conversation.AssigneeMemberIds.Count > 0)
        {
            return null;
        }

        RoutingSettings settings = await _routing.GetSettingsAsync(organizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (settings.Mode is not (RoutingMode.RoundRobin or RoutingMode.LoadBalanced))
        {
            return null;
        }

        IReadOnlyList<RoutingAgent> pool = await _routing.GetAgentsAsync(organizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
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

        AutoAssignResult result = await _routing
            .TryAutoAssignAsync(organizationId, conversationId, BuildRequest(settings, candidates, sticky), ct)
            .ConfigureAwait(false);
        if (result.AssignedMemberId is not { } assigned)
        {
            return null;
        }

        _logger.ConversationRouted(organizationId.Value, conversationId, assigned);
        await this.PublishConversationChangedAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        return new MemberId(assigned);
    }

    /// <inheritdoc />
    public async Task<int> DrainQueueAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        IReadOnlyList<Guid> accounts = await _routing.ListAutoRoutedAccountsAsync(organizationId, ct).ConfigureAwait(false);
        int assigned = 0;
        for (int i = 0; i < accounts.Count; i++)
        {
            IReadOnlyList<QueuedConversation> queued = await _routing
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
        IReadOnlyList<EscalationCandidate> candidates = await _routing
            .ListEscalationCandidatesAsync(organizationId, _time.GetUtcNow(), EscalationBatchSize, ct)
            .ConfigureAwait(false);
        int escalated = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            EscalationCandidate candidate = candidates[i];
            OmniConversationRecord? conversation = await _conversations
                .GetConversationAsync(organizationId, candidate.ConversationId, ct)
                .ConfigureAwait(false);
            if (conversation is null || conversation.State != ConversationState.Open || conversation.AssigneeMemberIds.Count == 0)
            {
                continue;
            }

            RoutingSettings settings = await _routing.GetSettingsAsync(organizationId, candidate.ChannelAccountId, ct).ConfigureAwait(false);
            IReadOnlyList<RoutingAgent> pool = await _routing.GetAgentsAsync(organizationId, candidate.ChannelAccountId, ct).ConfigureAwait(false);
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
            AutoAssignResult result = await _routing
                .TryEscalateAsync(organizationId, candidate.ConversationId, request, ct)
                .ConfigureAwait(false);
            if (result.AssignedMemberId is { } extra)
            {
                escalated++;
                _logger.ConversationEscalated(organizationId.Value, candidate.ConversationId, extra);
                await this.PublishConversationChangedAsync(organizationId, candidate.ConversationId, ct).ConfigureAwait(false);
            }
        }

        _logger.RoutingPass(organizationId.Value, 0, escalated);
        return escalated;
    }

    private static OpStatus Validate(SetOmniRoutingSettingsCommand command)
    {
        RoutingSettings s = command.Settings;
        if (s.ChannelAccountId == Guid.Empty
            || !Enum.IsDefined(s.Mode)
            || !Enum.IsDefined(s.OnlinePolicy)
            || !Enum.IsDefined(s.Visibility)
            || !Enum.IsDefined(s.OffHoursPolicy)
            || s.MaxUnrepliedPerAgent is < 0 or > 10_000
            || s.EscalateUnreadAfterMinutes is < 0 or > MaxEscalationMinutes
            || s.EscalationMaxExtraAgents is < 0 or > MaxEscalationAgents
            || s.UtcOffsetMinutes is < -720 or > 840
            || command.Agents.Count > MaxAgents)
        {
            return OpStatus.Invalid;
        }

        for (int i = 0; i < s.WorkingDays.Count; i++)
        {
            WorkingDay day = s.WorkingDays[i];
            if (day.DayOfWeek > 6 || day.StartMinute is < 0 or > 1440 || day.EndMinute is < 0 or > 1440)
            {
                return OpStatus.Invalid;
            }
        }

        HashSet<Guid> seen = [];
        for (int i = 0; i < command.Agents.Count; i++)
        {
            RoutingAgent agent = command.Agents[i];
            if (agent.MemberId == Guid.Empty || agent.Weight is < 1 or > MaxWeight || !seen.Add(agent.MemberId))
            {
                return OpStatus.Invalid;
            }
        }

        return OpStatus.Ok;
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
        IReadOnlyList<AgentStatus> rows = await _routing.ListAvailabilityAsync(organizationId, ct).ConfigureAwait(false);
        Dictionary<Guid, AgentAvailability> statuses = [];
        for (int i = 0; i < rows.Count; i++)
        {
            statuses[rows[i].MemberId] = rows[i].Availability;
        }

        return statuses;
    }

    private async Task<Guid?> FindStickyAsync(
        OrganizationId organizationId,
        OmniConversationRecord conversation,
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
            IReadOnlyList<AgentLoad> loads = await _routing.GetLoadsAsync(organizationId, available, ct).ConfigureAwait(false);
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

    private OmniAgentAvailabilityRow BuildRow(
        OrganizationId organizationId,
        Guid memberId,
        Dictionary<Guid, AgentAvailability> statuses,
        Dictionary<Guid, AgentLoad> loads)
    {
        AgentAvailability availability = statuses.TryGetValue(memberId, out AgentAvailability found) ? found : AgentAvailability.Available;
        _ = loads.TryGetValue(memberId, out AgentLoad load);
        return new OmniAgentAvailabilityRow(
            memberId,
            availability,
            _presence.IsOnline(organizationId, new MemberId(memberId)),
            load.OpenAssigned,
            load.Unreplied);
    }

    private async Task<bool> CanSeeAsync(RequestContext context, OmniConversationRecord conversation, CancellationToken ct)
    {
        if (context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            return true;
        }

        RoutingSettings settings = await _routing
            .GetSettingsAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return OmniVisibilityPolicy.CanSee(settings.Visibility, false, conversation.AssigneeMemberIds, context.MemberId.Value);
    }

    private async Task<OpStatus> GateAsync(RequestContext context, string permission, CancellationToken ct)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_members, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(permission) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishConversationChangedAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct)
    {
        try
        {
            OmniConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, conversationId, ct)
                .ConfigureAwait(false);
            if (summary is not null)
            {
                await _realtime.PublishOmniConversationChangedAsync(organizationId, summary, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, conversationId);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishSettingsChangedAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        try
        {
            await _realtime.PublishOmniRoutingSettingsChangedAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, channelAccountId);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishAvailabilityChangedAsync(OrganizationId organizationId, OmniAgentAvailabilityRow row, CancellationToken ct)
    {
        try
        {
            await _realtime.PublishOmniAgentAvailabilityChangedAsync(organizationId, row, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, row.MemberId);
        }
    }
}
