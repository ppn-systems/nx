// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;

namespace Nx.Host.Composition;

/// <summary>Bundle of the segregated omnichannel persistence ports backed by one PostgreSQL data source.</summary>
internal sealed record OmnichannelStores
{
    /// <summary>Gets the cross-organization channel registry store.</summary>
    public required IChannelRegistryStore Registry { get; init; }

    /// <summary>Gets the channel account and session material store.</summary>
    public required IChannelAccountStore Accounts { get; init; }

    /// <summary>Gets the egress proxy store.</summary>
    public required IEgressProxyStore Proxies { get; init; }

    /// <summary>Gets the connector command store.</summary>
    public required IConnectorCommandStore Commands { get; init; }

    /// <summary>Gets the inbound provider event inbox store.</summary>
    public required IInboundEventStore InboundEvents { get; init; }

    /// <summary>Gets the inbound message application store.</summary>
    public required IInboundMessageStore InboundMessages { get; init; }

    /// <summary>Gets the conversation store.</summary>
    public required IConversationStore Conversations { get; init; }

    /// <summary>Gets the message read store.</summary>
    public required IChannelMessageStore Messages { get; init; }

    /// <summary>Gets the outbound message and internal note store.</summary>
    public required IOutboundMessageStore OutboundMessages { get; init; }

    /// <summary>Gets the recall and reaction action store.</summary>
    public required IReactionJobStore MessageActions { get; init; }


    /// <summary>Gets the media storage object store.</summary>
    public required IMediaObjectStore Media { get; init; }

    /// <summary>Gets the conversation marker (pin, mute, manual unread) intent store.</summary>
    public required IConversationMarkerStore Markers { get; init; }

    /// <summary>Gets the group participants read store, derived from inbound group messages.</summary>
    public required IGroupParticipantStore GroupParticipants { get; init; }

    public required IChannelPollActionStore PollActions { get; init; }
}
