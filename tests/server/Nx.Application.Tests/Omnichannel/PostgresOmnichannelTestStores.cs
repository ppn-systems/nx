// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;

namespace Nx.Application.Tests.Omnichannel;

/// <summary>One PostgreSQL-backed store per omnichannel persistence port over a single data source.</summary>
internal sealed class PostgresOmnichannelTestStores
{
    /// <summary>Initializes the stores over <paramref name="dataSource"/>.</summary>
    internal PostgresOmnichannelTestStores(NpgsqlDataSource dataSource)
    {
        this.Registry = new PostgresChannelRegistryStore(dataSource);
        this.Accounts = new PostgresChannelAccountStore(dataSource);
        this.Commands = new PostgresConnectorCommandStore(dataSource);
        this.InboundEvents = new PostgresInboundEventStore(dataSource);
        this.InboundMessages = new PostgresInboundMessageStore(dataSource);
        this.Conversations = new PostgresConversationStore(dataSource);
        this.Messages = new PostgresChannelMessageStore(dataSource);
        this.OutboundMessages = new PostgresOutboundMessageStore(dataSource);
        this.OutboundJobs = new PostgresOutboundJobStore(dataSource);
        this.MessageActions = new PostgresReactionJobStore(dataSource);
        this.MessageStates = new PostgresChannelMessageStateStore(dataSource);
        this.Media = new PostgresMediaObjectStore(dataSource);
        this.ContactAvatars = new PostgresContactAvatarStore(dataSource);
    }

    /// <summary>Gets the Registry store.</summary>
    internal IChannelRegistryStore Registry { get; }

    /// <summary>Gets the Accounts store.</summary>
    internal IChannelAccountStore Accounts { get; }

    /// <summary>Gets the Commands store.</summary>
    internal IConnectorCommandStore Commands { get; }

    /// <summary>Gets the InboundEvents store.</summary>
    internal IInboundEventStore InboundEvents { get; }

    /// <summary>Gets the InboundMessages store.</summary>
    internal IInboundMessageStore InboundMessages { get; }

    /// <summary>Gets the Conversations store.</summary>
    internal IConversationStore Conversations { get; }

    /// <summary>Gets the Messages store.</summary>
    internal IChannelMessageStore Messages { get; }

    /// <summary>Gets the OutboundMessages store.</summary>
    internal IOutboundMessageStore OutboundMessages { get; }

    /// <summary>Gets the OutboundJobs store.</summary>
    internal IOutboundJobStore OutboundJobs { get; }

    /// <summary>Gets the MessageActions store.</summary>
    internal IReactionJobStore MessageActions { get; }

    /// <summary>Gets the MessageStates store.</summary>
    internal IChannelMessageStateStore MessageStates { get; }

    /// <summary>Gets the Media store.</summary>
    internal IMediaObjectStore Media { get; }

    /// <summary>Gets the ContactAvatars store.</summary>
    internal IContactAvatarStore ContactAvatars { get; }
}
