// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>
/// Thin facade over the omnichannel routing collaborators (settings, availability, self-claim and the distribution
/// engine), which are injected; it exposes them as one <see cref="IRoutingService"/> to the handlers and workers.
/// </summary>
public sealed class RoutingService : IRoutingService
{
    private readonly IRoutingSettingsService _settings;
    private readonly IAgentAvailabilityService _availability;
    private readonly IConversationTakeService _take;
    private readonly IRoutingEngine _engine;

    /// <summary>Initializes a new <see cref="RoutingService"/>.</summary>
    public RoutingService(
        IRoutingSettingsService settings,
        IAgentAvailabilityService availability,
        IConversationTakeService take,
        IRoutingEngine engine)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(availability);
        ArgumentNullException.ThrowIfNull(take);
        ArgumentNullException.ThrowIfNull(engine);

        _settings = settings;
        _availability = availability;
        _take = take;
        _engine = engine;
    }

    /// <inheritdoc />
    public Task<RoutingSettingsResult> GetSettingsAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
        => _settings.GetSettingsAsync(context, channelAccountId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetSettingsAsync(RequestContext context, SetRoutingSettingsCommand command, CancellationToken ct = default)
        => _settings.SetSettingsAsync(context, command, ct);

    /// <inheritdoc />
    public Task<OpStatus> ResetCycleAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
        => _settings.ResetCycleAsync(context, channelAccountId, ct);

    /// <inheritdoc />
    public Task<AgentAvailabilityResult> ListAvailabilityAsync(RequestContext context, CancellationToken ct = default)
        => _availability.ListAvailabilityAsync(context, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetAvailabilityAsync(RequestContext context, Guid memberId, AgentAvailability availability, CancellationToken ct = default)
        => _availability.SetAvailabilityAsync(context, memberId, availability, ct);

    /// <inheritdoc />
    public Task<OpStatus> TakeConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct = default)
        => _take.TakeConversationAsync(context, conversationId, ct);

    /// <inheritdoc />
    public Task<MemberId?> RouteConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
        => _engine.RouteConversationAsync(organizationId, conversationId, ct);

    /// <inheritdoc />
    public Task<int> DrainQueueAsync(OrganizationId organizationId, CancellationToken ct = default)
        => _engine.DrainQueueAsync(organizationId, ct);

    /// <inheritdoc />
    public Task<int> EscalateAsync(OrganizationId organizationId, CancellationToken ct = default)
        => _engine.EscalateAsync(organizationId, ct);
}
