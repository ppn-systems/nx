// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Resolves the visibility mode and assignees of a conversation for per-connection realtime filtering.</summary>
public sealed class OmniAudienceResolver : IOmniAudienceResolver
{
    private readonly IConversationStore _conversations;
    private readonly IOmniRoutingStore _routing;

    /// <summary>Initializes a new <see cref="OmniAudienceResolver"/>.</summary>
    public OmniAudienceResolver(IConversationStore conversations, IOmniRoutingStore routing)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(routing);
        _conversations = conversations;
        _routing = routing;
    }

    /// <inheritdoc />
    public async Task<OmniAudience> ResolveAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        OmniConversationRecord? conversation = await _conversations
            .GetConversationAsync(organizationId, conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null)
        {
            return OmniAudience.Everyone;
        }

        RoutingSettings settings = await _routing
            .GetSettingsAsync(organizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return new OmniAudience(settings.Visibility, conversation.AssigneeMemberIds);
    }
}
