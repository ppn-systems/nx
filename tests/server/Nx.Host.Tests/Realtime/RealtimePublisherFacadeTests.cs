// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class RealtimePublisherFacadeTests
{
    private readonly RealtimeTestKit _kit = new();

    private RealtimePublisher Create() => new(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry);

    [Fact]
    public async Task RealtimePublisher_ImplementsEveryRealtimeInterface()
    {
        await using RealtimePublisher publisher = this.Create();

        _ = Assert.IsType<IRealtimePublisher>(publisher, exactMatch: false);
        _ = Assert.IsType<IChatRealtimeNotifier>(publisher, exactMatch: false);
        _ = Assert.IsType<IRealtimeGroupManager>(publisher, exactMatch: false);
        _ = Assert.IsType<ISessionRealtimeControl>(publisher, exactMatch: false);
        _ = Assert.IsType<IOmnichannelRealtimeNotifier>(publisher, exactMatch: false);
        _ = Assert.IsType<IAsyncDisposable>(publisher, exactMatch: false);
    }

    [Fact]
    public async Task DisposeAsync_DisposesTheRoomDispatchers()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember());
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), reader.Connection, CancellationToken.None);
        RealtimePublisher publisher = this.Create();

        List<Task> pending = [];
        for (int seq = 1; seq <= 3; seq++)
        {
            pending.Add(publisher.PublishRoomMessageCreatedAsync(organization, RealtimeHelpers.Message(organization, room, seq), null, CancellationToken.None));
        }

        await publisher.DisposeAsync();
        await Task.WhenAll(pending);

        Assert.Equal(3, reader.Received.Count);
        await publisher.DisposeAsync();
        Assert.Equal(3, reader.Received.Count);
        Assert.Equal(3, _kit.Broadcaster.Multicasts.Count);
    }
}
