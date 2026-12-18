// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Self-claim of a conversation by the caller, re-checking permissions and visibility on every request.</summary>
public sealed class ConversationTakeService : IConversationTakeService
{
    private readonly IConversationStore _conversations;
    private readonly IRoutingSettingsStore _settings;
    private readonly IAutoAssignStore _autoAssign;
    private readonly RoutingAccessGuard _guard;
    private readonly RoutingEventPublisher _events;

    /// <summary>Initializes a new <see cref="ConversationTakeService"/>.</summary>
    public ConversationTakeService(
        IConversationStore conversations,
        IRoutingSettingsStore settings,
        IAutoAssignStore autoAssign,
        RoutingAccessGuard guard,
        RoutingEventPublisher events)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(autoAssign);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(events);

        _conversations = conversations;
        _settings = settings;
        _autoAssign = autoAssign;
        _guard = guard;
        _events = events;
    }

    /// <inheritdoc />
    public async Task<OpStatus> TakeConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty)
        {
            return OpStatus.Invalid;
        }

        ConversationRecord? conversation = await _conversations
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

            await _events.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }

        OpStatus claimed = await ConversationClaim.TryClaimAsync(_conversations, _autoAssign, context.OrganizationId, conversation, context.MemberId, ct).ConfigureAwait(false);
        if (claimed == OpStatus.Ok)
        {
            await _events.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        }

        return claimed;
    }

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

    private async Task<bool> CanSeeAsync(RequestContext context, ConversationRecord conversation, CancellationToken ct)
    {
        if (context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            return true;
        }

        RoutingSettings settings = await _settings
            .GetSettingsAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return VisibilityPolicy.CanSee(settings.Visibility, false, conversation.AssigneeMemberIds, context.MemberId.Value);
    }
}
