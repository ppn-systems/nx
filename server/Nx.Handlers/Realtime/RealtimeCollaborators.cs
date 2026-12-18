// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking;
using Nx.Abstractions.Omnichannel;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed record RealtimeCollaborators(
    ConnectionGroupMembership Membership,
    ChatRealtimeNotifier Chat,
    SessionRealtimeControl Sessions,
    OmnichannelRealtimeNotifier Omnichannel)
{
    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The chat notifier is owned by the RealtimePublisher facade, which disposes it.")]
    internal static RealtimeCollaborators Create(
        IConnectionHub hub,
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        ConnectionRegistry registry,
        IAudienceResolver? audienceResolver)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);

        ConnectionGroupMembership membership = new(hub, groups, registry);
        ConversationAudienceFanOut fanOut = new(broadcaster, groups, registry, audienceResolver);
        return new RealtimeCollaborators(
            membership,
            new ChatRealtimeNotifier(hub, broadcaster, groups, registry),
            new SessionRealtimeControl(registry, membership),
            new OmnichannelRealtimeNotifier(broadcaster, groups, registry, fanOut));
    }
}
