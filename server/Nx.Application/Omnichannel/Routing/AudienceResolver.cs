// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Resolves the visibility mode and assignees of a conversation for per-connection realtime filtering.</summary>
public sealed class AudienceResolver : IAudienceResolver
{
    private readonly IConversationStore _conversations;
    private readonly IRoutingSettingsStore _routing;

    /// <summary>Initializes a new <see cref="AudienceResolver"/>.</summary>
    public AudienceResolver(IConversationStore conversations, IRoutingSettingsStore routing)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(routing);
        _conversations = conversations;
        _routing = routing;
    }

    /// <inheritdoc />
    public async Task<Audience> ResolveAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        ConversationRecord? conversation = await _conversations
            .GetConversationAsync(organizationId, conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null)
        {
            return Audience.Everyone;
        }

        RoutingSettings settings = await _routing
            .GetSettingsAsync(organizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return new Audience(settings.Visibility, conversation.AssigneeMemberIds);
    }
}
