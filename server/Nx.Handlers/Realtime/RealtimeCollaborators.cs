// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Networking;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Handlers.Realtime.Notifiers;
using Nx.Handlers.Session;

namespace Nx.Handlers.Realtime;

internal sealed record RealtimeCollaborators(
    ConnectionGroupMembership Membership,
    ChatRealtimeNotifier Chat,
    SessionRealtimeControl Sessions,
    ConversationRealtimeNotifier Conversations,
    ContactRealtimeNotifier Contacts,
    FollowUpRealtimeNotifier FollowUps,
    CatalogRealtimeNotifier Catalogs,
    RoutingRealtimeNotifier Routing,
    ChannelAccountRealtimeNotifier ChannelAccounts,
    RoomPresenceNotifier Presence,
    OrganizationRealtimeNotifier Organization,
    AnnouncementRealtimeNotifier Announcements,
    DealRealtimeNotifier Deals)
{
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The chat notifier is owned by the RealtimePublisher facade, which disposes it.")]
    internal static RealtimeCollaborators Create(
        IConnectionHub hub,
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        ConnectionRegistry registry,
        IAudienceResolver? audienceResolver,
        ILogger? logger = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(registry);

        RealtimeFailureLog failures = logger is null
            ? RealtimeFailureLog.Disabled
            : new RealtimeFailureLog(logger, time ?? TimeProvider.System, RealtimeFailureLog.DefaultWindow);
        if (logger is not null)
        {
            registry.Logger = logger;
        }

        IAudienceResolver resolver = audienceResolver ?? new ManagersOnlyAudienceResolver(failures);
        ConnectionGroupMembership membership = new(hub, groups, registry);
        ConversationAudienceFanOut fanOut = new(broadcaster, groups, registry, resolver, failures);
        RealtimeSender sender = new(broadcaster, groups, registry, failures);
        return new RealtimeCollaborators(
            membership,
            new ChatRealtimeNotifier(hub, broadcaster, groups, registry, failures),
            new SessionRealtimeControl(registry, membership, failures),
            new ConversationRealtimeNotifier(fanOut, failures),
            new ContactRealtimeNotifier(fanOut, failures),
            new FollowUpRealtimeNotifier(fanOut, broadcaster, groups, failures),
            new CatalogRealtimeNotifier(sender),
            new RoutingRealtimeNotifier(sender),
            new ChannelAccountRealtimeNotifier(sender, broadcaster, groups, failures),
            new RoomPresenceNotifier(hub, broadcaster, groups, failures),
            new OrganizationRealtimeNotifier(broadcaster, groups, failures),
            new AnnouncementRealtimeNotifier(broadcaster, groups, failures),
            new DealRealtimeNotifier(fanOut, sender, failures));
    }
}
