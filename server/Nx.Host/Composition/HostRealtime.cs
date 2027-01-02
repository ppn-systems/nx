// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Realtime;
using Nx.Handlers.Session;

namespace Nx.Host.Composition;

/// <summary>What exists only once the hub of a host is made, for composition to build the services from.</summary>
/// <param name="Registry">The connection registry.</param>
/// <param name="Publisher">The realtime publisher of sessions, members, chat and roles.</param>
/// <param name="Notifiers">The omnichannel notifiers.</param>
/// <param name="Presence">The notifier of who is in a chat room.</param>
/// <param name="Organization">The notifier of organization settings.</param>
/// <param name="Announcements">The announcement notifier.</param>
internal sealed record HostRealtime(
    ConnectionRegistry Registry,
    IRealtimePublisher Publisher,
    OmnichannelNotifiers Notifiers,
    IRoomPresenceNotifier Presence,
    IOrganizationRealtimeNotifier Organization,
    IAnnouncementRealtimeNotifier Announcements);
