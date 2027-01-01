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
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Routing settings administration: reads and replaces the per-account settings and pool, and restarts the weighted cycle.</summary>
public sealed class RoutingSettingsService : IRoutingSettingsService
{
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
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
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

        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (!RoutingSettingsRules.IsValid(command.Settings, command.Agents))
        {
            return OpStatus.Invalid;
        }

        List<MemberId> candidates = new(command.Agents.Count);
        for (int i = 0; i < command.Agents.Count; i++)
        {
            candidates.Add(new MemberId(command.Agents[i].MemberId));
        }

        IReadOnlyList<RoutingAgent> pool = await _settings
            .GetAgentsAsync(context.OrganizationId, command.Settings.ChannelAccountId, ct)
            .ConfigureAwait(false);
        HashSet<MemberId> present = [];
        for (int i = 0; i < pool.Count; i++)
        {
            _ = present.Add(new MemberId(pool[i].MemberId));
        }

        // A present member who is not Active passes and is saved as sent, so that unlocking brings the member back.
        (OpStatus memberStatus, _) = await OrganizationMemberValidator
            .ValidateReplacementMembersAsync(_members, context.OrganizationId, candidates, present, ct)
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
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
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
}
