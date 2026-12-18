// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Routing settings administration: reads and replaces the per-account settings and pool, and restarts the weighted cycle.</summary>
public sealed class RoutingSettingsService : IRoutingSettingsService
{
    private const int MaxAgents = 200;

    /// <summary>Maximum working-day windows (seven days with up to four windows each); a default the owner may change.</summary>
    private const int MaxWorkingDays = 28;
    private const int MaxWeight = 100;
    private const int MaxEscalationMinutes = 7 * 24 * 60;
    private const int MaxEscalationAgents = 10;

    private readonly IChannelAccountStore _accounts;
    private readonly IRoutingSettingsStore _settings;
    private readonly IMemberDirectoryReader _members;
    private readonly RoutingAccessGuard _guard;
    private readonly RoutingEventPublisher _events;

    /// <summary>Initializes a new <see cref="RoutingSettingsService"/>.</summary>
    public RoutingSettingsService(
        IChannelAccountStore accounts,
        IRoutingSettingsStore settings,
        IMemberDirectoryReader members,
        RoutingAccessGuard guard,
        RoutingEventPublisher events)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(events);

        _accounts = accounts;
        _settings = settings;
        _members = members;
        _guard = guard;
        _events = events;
    }

    /// <inheritdoc />
    public async Task<RoutingSettingsResult> GetSettingsAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new RoutingSettingsResult(gate, RoutingSettings.CreateDefault(channelAccountId), []);
        }

        ChannelAccountRecord? account = channelAccountId == Guid.Empty
            ? null
            : await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return new RoutingSettingsResult(OpStatus.NotFound, RoutingSettings.CreateDefault(channelAccountId), []);
        }

        RoutingSettings settings = await _settings.GetSettingsAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        IReadOnlyList<RoutingAgent> agents = await _settings.GetAgentsAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        return new RoutingSettingsResult(OpStatus.Ok, settings, agents);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetSettingsAsync(RequestContext context, SetRoutingSettingsCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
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

        RoutingSettings? saved = await _settings
            .SaveSettingsAsync(context.OrganizationId, command.Settings, command.Agents, command.ApplyNewWeightsNow, context.MemberId, ct)
            .ConfigureAwait(false);
        if (saved is null)
        {
            return OpStatus.NotFound;
        }

        await _events.PublishSettingsChangedAsync(context.OrganizationId, command.Settings.ChannelAccountId, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ResetCycleAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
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

        await _settings.ResetCycleAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        await _events.PublishSettingsChangedAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    private static OpStatus Validate(SetRoutingSettingsCommand command)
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
            || s.WorkingDays.Count > MaxWorkingDays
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
}
