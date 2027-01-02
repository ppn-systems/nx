// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Routing;

namespace Nx.Host.Composition;

/// <summary>The omnichannel notifiers of one built host, for composition to hand each consumer the ones it calls.</summary>
/// <param name="Conversations">Conversations and their messages.</param>
/// <param name="Contacts">Contacts.</param>
/// <param name="FollowUps">The follow-up notifier.</param>
/// <param name="Catalogs">Tag and quick-reply catalogs.</param>
/// <param name="Routing">Routing settings and agent availability.</param>
/// <param name="ChannelAccounts">Channel accounts.</param>
/// <param name="Deals">Deals and their steps.</param>
internal sealed record OmnichannelNotifiers(
    IConversationRealtimeNotifier Conversations,
    IContactRealtimeNotifier Contacts,
    IFollowUpRealtimeNotifier FollowUps,
    ICatalogRealtimeNotifier Catalogs,
    IRoutingRealtimeNotifier Routing,
    IChannelAccountRealtimeNotifier ChannelAccounts,
    IDealRealtimeNotifier Deals);
