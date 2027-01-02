// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.Organization;

/// <summary>The own devices page: this device is listed first, and one act ends every other.</summary>
public sealed class OwnDevicesTests
{
    private static readonly Guid s_member = Guid.CreateVersion7();
    private static readonly DeviceSessionSnapshot s_phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
    private static readonly DeviceSessionSnapshot s_here = new(Guid.CreateVersion7(), "Here", 1, 2, true);
    private static readonly DeviceSessionSnapshot s_desk = new(Guid.CreateVersion7(), "Desk", 1, 2, false);

    private readonly IDeviceSessionSocketClient _client = Substitute.For<IDeviceSessionSocketClient>();
    private int _signedOut;

    public OwnDevicesTests()
        => _ = _client.RevokeDeviceSessionAsync(s_member, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));

    [Fact]
    public async Task ThisDeviceIsFirst_AndEndingTheOthers_LeavesItSignedIn()
    {
        DeviceSessionsScreen screen = await this.LoadedAsync().ConfigureAwait(true);
        Assert.Equal(s_here, screen.ThisDeviceFirst[0]);
        Assert.Equal(2, screen.Others);

        screen.RequestRevokeOthers();
        Assert.True(screen.IsAskingOthers);
        Assert.True(await screen.RevokeOthersAsync(TimeProvider.System, static () => { }).ConfigureAwait(true));

        Assert.Equal([s_here], screen.Rows);
        Assert.False(screen.IsAskingOthers);
        Assert.Equal(0, _signedOut);
        _ = await _client.DidNotReceive().RevokeDeviceSessionAsync(s_member, s_here.DeviceSessionId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ADeviceThatStaysSignedIn_IsNamed()
    {
        _ = _client.RevokeDeviceSessionAsync(s_member, s_desk.DeviceSessionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Forbidden));
        DeviceSessionsScreen screen = await this.LoadedAsync().ConfigureAwait(true);

        screen.RequestRevokeOthers();
        Assert.False(await screen.RevokeOthersAsync(TimeProvider.System, static () => { }).ConfigureAwait(true));

        Assert.Equal("Desk", Assert.Single(screen.Failures).DeviceName);
        Assert.Equal([s_here, s_desk], screen.ThisDeviceFirst);
    }

    private async Task<DeviceSessionsScreen> LoadedAsync()
    {
        _ = _client.ListMemberDeviceSessionsAsync(s_member, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DeviceSessionSnapshot>)[s_phone, s_here, s_desk])));
        DeviceSessionsScreen screen = new(() => _client, s_member, () => { _signedOut++; return Task.CompletedTask; });
        await screen.LoadAsync().ConfigureAwait(false);
        return screen;
    }
}
