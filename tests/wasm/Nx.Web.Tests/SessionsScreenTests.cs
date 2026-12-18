// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Screens;
using NSubstitute;
using Xunit;

namespace Nx.Web.Tests;

public sealed class SessionsScreenTests
{
    private static readonly Guid s_member = Guid.CreateVersion7();

    private static IIdentitySocketClient NewClient(DeviceSessionSnapshot[] rows)
    {
        IIdentitySocketClient client = Substitute.For<IIdentitySocketClient>();
        IReadOnlyList<DeviceSessionSnapshot> list = rows;
        _ = client.ListMemberDeviceSessionsAsync(s_member, Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, list)));
        _ = client.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        return client;
    }

    [Fact]
    public async Task Revoke_Ok_RemovesRow()
    {
        DeviceSessionSnapshot phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
        DeviceSessionSnapshot laptop = new(Guid.CreateVersion7(), "Laptop", 1, 2, false);
        IIdentitySocketClient client = NewClient([phone, laptop]);
        int signedOut = 0;
        SessionsScreen screen = new(() => client, s_member, () => { signedOut++; return Task.CompletedTask; });
        await screen.LoadAsync();

        bool ok = await screen.RevokeAsync(phone);

        Assert.True(ok);
        Assert.Equal(laptop, Assert.Single(screen.Rows));
        Assert.Equal(0, signedOut);
        _ = await client.Received(1).RevokeDeviceSessionAsync(s_member, phone.DeviceSessionId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RevokeCurrent_SignsOut()
    {
        DeviceSessionSnapshot current = new(Guid.CreateVersion7(), "This browser", 1, 2, true);
        IIdentitySocketClient client = NewClient([current]);
        int signedOut = 0;
        SessionsScreen screen = new(() => client, s_member, () => { signedOut++; return Task.CompletedTask; });
        await screen.LoadAsync();

        bool ok = await screen.RevokeAsync(current);

        Assert.True(ok);
        Assert.Equal(1, signedOut);
    }
}
