// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Routing;
using Nx.Application.Access;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Agent availability: lists receive status, presence and workload, and sets an agent's receive status.</summary>
public sealed class AgentAvailabilityService : IAgentAvailabilityService
{
    private readonly IChannelAccountStore _accounts;
    private readonly IRoutingSettingsStore _settings;
    private readonly IAgentAvailabilityStore _availability;
    private readonly IMemberDirectoryReader _members;
    private readonly IAgentPresence _presence;
    private readonly IRoutingEngine _engine;
    private readonly RoutingEventPublisher _events;

    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="AgentAvailabilityService"/>.</summary>
    public AgentAvailabilityService(
        IChannelAccountStore accounts,
        IRoutingSettingsStore settings,
        IAgentAvailabilityStore availability,
        IMemberDirectoryReader members,
        IAgentPresence presence,
        IRoutingEngine engine,
        RoutingEventPublisher events,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(availability);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(presence);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(events);

        _accounts = accounts;
        _settings = settings;
        _availability = availability;
        _members = members;
        _presence = presence;
        _engine = engine;
        _events = events;
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<AgentAvailabilityResult> ListAvailabilityAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new AgentAvailabilityResult(gate, []);
        }

        HashSet<Guid> memberIds = [context.MemberId.Value];
        IReadOnlyList<ChannelAccountRecord> accounts = await _accounts.ListChannelAccountsAsync(context.OrganizationId, ct).ConfigureAwait(false);
        if (accounts.Count > 0)
        {
            List<Guid> accountIds = new(accounts.Count);
            for (int i = 0; i < accounts.Count; i++)
            {
                accountIds.Add(accounts[i].Id);
            }

            IReadOnlyList<Guid> poolMembers = await _settings.ListPoolMemberIdsAsync(context.OrganizationId, accountIds, ct).ConfigureAwait(false);
            for (int i = 0; i < poolMembers.Count; i++)
            {
                _ = memberIds.Add(poolMembers[i]);
            }
        }

        IReadOnlyList<AgentStatus> statuses = await _availability.ListAvailabilityAsync(context.OrganizationId, ct).ConfigureAwait(false);
        Dictionary<Guid, AgentAvailability> byMember = [];
        for (int i = 0; i < statuses.Count; i++)
        {
            byMember[statuses[i].MemberId] = statuses[i].Availability;
            _ = memberIds.Add(statuses[i].MemberId);
        }

        List<Guid> ordered = [.. memberIds];
        ordered.Sort();
        IReadOnlyList<AgentLoad> loads = await _availability.GetLoadsAsync(context.OrganizationId, ordered, ct).ConfigureAwait(false);
        Dictionary<Guid, AgentLoad> loadByMember = [];
        for (int i = 0; i < loads.Count; i++)
        {
            loadByMember[loads[i].MemberId] = loads[i];
        }

        List<AgentAvailabilityRow> rows = new(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            rows.Add(this.BuildRow(context.OrganizationId, ordered[i], byMember, loadByMember));
        }

        return new AgentAvailabilityResult(OpStatus.Ok, rows);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetAvailabilityAsync(
        RequestContext context,
        Guid memberId,
        AgentAvailability availability,
        CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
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
            AgentAvailability current = await _availability.GetAvailabilityAsync(context.OrganizationId, target, ct).ConfigureAwait(false);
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

        // A member's own status is daily work, not administration.
        AuditLogEntry? audit = isSelf
            ? null
            : AuditLogEntry.Create(
                context.OrganizationId,
                context.MemberId,
                AuditAction.AgentAvailabilityChanged,
                _time.GetUtcNow(),
                targetMemberId: target,
                detailJson: AuditDetail.AvailabilityState((int)availability));
        await _availability.SetAvailabilityAsync(context.OrganizationId, target, availability, context.MemberId, audit, ct).ConfigureAwait(false);

        // Committed: the read for the event is not cancelled with the request, or nobody would be told.
        IReadOnlyList<AgentLoad> loads = await _availability.GetLoadsAsync(context.OrganizationId, [target.Value], CancellationToken.None).ConfigureAwait(false);
        Dictionary<Guid, AgentAvailability> statuses = new() { [target.Value] = availability };
        Dictionary<Guid, AgentLoad> loadByMember = [];
        for (int i = 0; i < loads.Count; i++)
        {
            loadByMember[loads[i].MemberId] = loads[i];
        }

        await _events.PublishAvailabilityChangedAsync(
            context.OrganizationId,
            this.BuildRow(context.OrganizationId, target.Value, statuses, loadByMember)).ConfigureAwait(false);

        // An agent coming back may unblock queued conversations.
        if (availability == AgentAvailability.Available)
        {
            _ = await _engine.DrainQueueAsync(context.OrganizationId, CancellationToken.None).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    private AgentAvailabilityRow BuildRow(
        OrganizationId organizationId,
        Guid memberId,
        Dictionary<Guid, AgentAvailability> statuses,
        Dictionary<Guid, AgentLoad> loads)
    {
        AgentAvailability availability = statuses.TryGetValue(memberId, out AgentAvailability found) ? found : AgentAvailability.Available;
        _ = loads.TryGetValue(memberId, out AgentLoad load);
        return new AgentAvailabilityRow(
            memberId,
            availability,
            _presence.IsOnline(organizationId, new MemberId(memberId)),
            load.Unreplied);
    }
}
