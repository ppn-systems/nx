// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Socket.Abstractions;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionIdentityTests
{
    [Fact]
    public void DeleteCustomRoleAsync_SendsSlugAndReturnsStatus()
    {
        // The request carries the slug on the DeleteCustomRole opcode ...
        using DeleteCustomRole request = new();
        SocketSession.PopulateDeleteCustomRole(request, "team-lead");
        using DeleteCustomRole copy = DeleteCustomRole.Deserialize(request.Serialize());

        Assert.Equal(IdentityOpCode.DeleteCustomRole, DeleteCustomRole.StaticOpCode);
        Assert.Equal("team-lead", copy.Slug);

        // ... a null slug is sent as empty (the server rejects it as Invalid) ...
        using DeleteCustomRole empty = new();
        SocketSession.PopulateDeleteCustomRole(empty, null);
        Assert.Equal(string.Empty, empty.Slug);

        // ... and the status of the shared mutation reply is what the caller receives.
        Type method = typeof(IIdentitySocketClient);
        Assert.Equal(typeof(Task<OpStatus>), method.GetMethod(nameof(IIdentitySocketClient.DeleteCustomRoleAsync))!.ReturnType);
    }

    [Fact]
    public async Task DeleteCustomRoleAsync_DisposedSession_Throws()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("wss://nx.example.com/ws/"),
            ServerPublicKeyHex = new string('a', 64),
        });
        await session.DisposeAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => session.DeleteCustomRoleAsync("team-lead")).ConfigureAwait(true);
    }

    [Fact]
    public void SignOutSessionAsync_SendsAllDevicesFlagOnSignOutOpcode()
    {
        Assert.Equal(IdentityOpCode.SignOutSession, SignOutSession.StaticOpCode);

        foreach (bool allDevices in new[] { true, false })
        {
            using SignOutSession request = new();
            SocketSession.PopulateSignOutSession(request, allDevices);
            using SignOutSession copy = SignOutSession.Deserialize(request.Serialize());

            Assert.Equal(allDevices, copy.AllDevices);
        }

        Type method = typeof(IIdentitySocketClient);
        Assert.Equal(typeof(Task<OpStatus>), method.GetMethod(nameof(IIdentitySocketClient.SignOutSessionAsync))!.ReturnType);
    }

    [Fact]
    public async Task SignOutSessionAsync_DisposedSession_Throws()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("wss://nx.example.com/ws/"),
            ServerPublicKeyHex = new string('a', 64),
        });
        await session.DisposeAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => session.SignOutSessionAsync()).ConfigureAwait(true);
    }
}
