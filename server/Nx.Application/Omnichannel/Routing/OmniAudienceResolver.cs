// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Resolves the visibility mode and assignees of a conversation for per-connection realtime filtering.</summary>
public sealed class OmniAudienceResolver : IOmniAudienceResolver
{
    private readonly IOmnichannelStore _store;
    private readonly IOmniRoutingStore _routing;

    /// <summary>Initializes a new <see cref="OmniAudienceResolver"/>.</summary>
    public OmniAudienceResolver(IOmnichannelStore store, IOmniRoutingStore routing)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(routing);
        _store = store;
        _routing = routing;
    }

    /// <inheritdoc />
    public async Task<OmniAudience> ResolveAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        OmniConversationRecord? conversation = await _store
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
