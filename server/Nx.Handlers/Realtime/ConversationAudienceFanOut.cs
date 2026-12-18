// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed class ConversationAudienceFanOut
{
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly ConnectionRegistry _registry;
    private readonly IAudienceResolver? _audienceResolver;

    public ConversationAudienceFanOut(
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        ConnectionRegistry registry,
        IAudienceResolver? audienceResolver)
    {
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);
        _broadcaster = broadcaster;
        _groups = groups;
        _registry = registry;
        _audienceResolver = audienceResolver;
    }

    internal async Task<Audience> ResolveAudienceAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct)
    {
        if (_audienceResolver is null)
        {
            return Audience.Everyone;
        }

        // Fail closed: when the audience cannot be resolved nobody outside the managers receives the push
        // and clients converge through the sync operations.
        try
        {
            return await _audienceResolver.ResolveAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            return new Audience(VisibilityMode.AssignedOnly, []);
        }
    }

    // Per-connection visibility filtering: previews never reach agents outside the inbox visibility mode.
    internal async Task FanOutAsync<TPacket>(OrganizationId organizationId, Audience audience, TPacket packet, CancellationToken ct)
        where TPacket : class, IPacket
    {
        bool everyone = audience.Visibility == VisibilityMode.All
            || (audience.Visibility == VisibilityMode.AssignedAndUnassigned && audience.AssigneeMemberIds.Count == 0);
        if (everyone)
        {
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Omnichannel(organizationId), packet, true, ct)
                .ConfigureAwait(false);
            return;
        }

        await _broadcaster
            .MulticastAsync(_groups, RealtimeGroupNames.OmnichannelManager(organizationId), packet, true, ct)
            .ConfigureAwait(false);

        for (int i = 0; i < audience.AssigneeMemberIds.Count; i++)
        {
            IReadOnlyList<IConnection> connections = _registry.FindConnectionsByMember(organizationId, new MemberId(audience.AssigneeMemberIds[i]));
            for (int j = 0; j < connections.Count; j++)
            {
                IConnection connection = connections[j];
                if (connection.IsDisposed
                    || !_registry.TryGetPrincipal(connection.ConnectionId, out AuthenticatedPrincipal? principal)
                    || principal is null
                    || !principal.Permissions.HasPermission(Permissions.OmnichannelConversationRead)
                    || principal.Permissions.HasPermission(Permissions.OmnichannelConversationAssign))
                {
                    // Managers already received the packet through their group.
                    continue;
                }

                await connection.SendAsync(packet, true, ct).ConfigureAwait(false);
            }
        }
    }
}
