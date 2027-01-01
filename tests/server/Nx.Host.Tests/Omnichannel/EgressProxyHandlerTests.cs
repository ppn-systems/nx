// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Proxies.C2S;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Security;
using Nx.Host.Tests.Realtime;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

public sealed class EgressProxyHandlerTests
{
    private readonly RealtimeTestKit _kit = new();

    [Fact]
    public void EveryHandler_NeedsTheChannelAccountManagePermission()
    {
        MethodInfo[] handlers = [.. typeof(EgressProxyHandlers).GetMethods().Where(static m => m.GetCustomAttribute<PacketOpcodeAttribute>() is not null)];

        Assert.Equal(5, handlers.Length);
        Assert.All(handlers, static m => Assert.Equal(Permissions.OmnichannelChannelAccountManage, m.GetCustomAttribute<RequirePermissionAttribute>()!.Permission));
    }

    [Fact]
    public async Task AnonymousConnection_CallsNoService_OnAnyPacket()
    {
        IEgressProxyService service = Substitute.For<IEgressProxyService>();
        EgressProxyHandlers handlers = new(service, _kit.Registry);
        IConnection anonymous = Substitute.For<IConnection>();
        _ = anonymous.ConnectionId.Returns(77_002UL);

        using ListEgressProxies list = new();
        using UpsertEgressProxy upsert = new() { Name = "a", Host = "b", UserName = "c", Password = "d" };
        using DeleteEgressProxy delete = new() { ProxyId = Guid.CreateVersion7() };
        using SetChannelAccountProxy assign = new() { ChannelAccountId = Guid.CreateVersion7() };
        using CheckEgressProxy check = new() { ProxyId = Guid.CreateVersion7() };
        await handlers.HandleListEgressProxiesAsync(Context(anonymous, list)).ConfigureAwait(true);
        await handlers.HandleUpsertEgressProxyAsync(Context(anonymous, upsert)).ConfigureAwait(true);
        await handlers.HandleDeleteEgressProxyAsync(Context(anonymous, delete)).ConfigureAwait(true);
        await handlers.HandleSetChannelAccountProxyAsync(Context(anonymous, assign)).ConfigureAwait(true);
        await handlers.HandleCheckEgressProxyAsync(Context(anonymous, check)).ConfigureAwait(true);

        Assert.Empty(service.ReceivedCalls());
    }

    private static IPacketContext<TPacket> Context<TPacket>(IConnection connection, TPacket packet)
        where TPacket : class, IPacket
    {
        IPacketContext<TPacket> context = Substitute.For<IPacketContext<TPacket>>();
        _ = context.Sender.Returns(Substitute.For<IPacketSender>());
        _ = context.Connection.Returns(connection);
        _ = context.CancellationToken.Returns(CancellationToken.None);
        _ = context.Packet.Returns(packet);
        return context;
    }
}
