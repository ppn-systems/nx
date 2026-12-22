// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Satellites.Runtime.Ports;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class ConnectorRegistryTests
{
    [Fact]
    public void DuplicateKind_Throws()
        => _ = Assert.Throws<ArgumentException>(() => new ConnectorRegistry([new Plain(ChannelKind.FacebookPage), new Sender(ChannelKind.FacebookPage)]));

    [Fact]
    public void As_ReturnsTheCapabilityOrNull()
    {
        Sender sender = new(ChannelKind.FacebookPage);
        ConnectorRegistry registry = new([sender, new Plain(ChannelKind.ZaloPersonal)]);

        Assert.Same(sender, registry.As<IMessageSender>(ChannelKind.FacebookPage));
        Assert.Null(registry.As<IMessageSender>(ChannelKind.ZaloPersonal));
        Assert.Null(registry.As<IMessageSender>((ChannelKind)255));
    }

    [Fact]
    public void Get_UnknownKind_Throws()
    {
        ConnectorRegistry registry = new([new Plain(ChannelKind.FacebookPage)]);

        Assert.Equal(ChannelKind.FacebookPage, registry.Get(ChannelKind.FacebookPage).Kind);
        _ = Assert.Throws<KeyNotFoundException>(() => registry.Get(ChannelKind.ZaloPersonal));
    }

    private sealed class Plain(ChannelKind kind) : IChannelConnector
    {
        public ChannelKind Kind { get; } = kind;
    }

    private sealed class Sender(ChannelKind kind) : IMessageSender
    {
        public ChannelKind Kind { get; } = kind;

        public Task<IMessageSendBatch> BeginBatchAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
            => throw new NotSupportedException();
    }
}
