// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Platform;
using Nx.Shell.Services.Connection;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Nx.Socket.Sessions;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Connection;

/// <summary>The device name a password sign-in carries to the server.</summary>
// Sets something the whole process shares: the "Headless" collection runs while no other test does.
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class ServerConnectionGatewayDeviceNameTests : IDisposable
{
    private readonly string? _previousName = PhoneDeviceNameHost.Name;

    [Fact]
    public async Task SignInWithPasswordAsync_SendsTheNameThePhoneHeadInstalled()
    {
        PhoneDeviceNameHost.Name = "Google Pixel 8";

        Assert.Equal("Google Pixel 8", await SentDeviceNameAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task SignInWithPasswordAsync_WithoutAnInstalledName_SendsTheMachineName()
    {
        PhoneDeviceNameHost.Name = null;

        Assert.Equal(Environment.MachineName, await SentDeviceNameAsync().ConfigureAwait(true));
    }

    public void Dispose() => PhoneDeviceNameHost.Name = _previousName;

    // The server refuses the password, so the sign-in ends before a workspace or a local store is opened.
    private static async Task<string> SentDeviceNameAsync()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.IsNegotiated.Returns(true);
        _ = socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(new WireHelloOutcome(WireHelloStatus.Ok, 0));
        string? sent = null;
        _ = socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                sent = call.ArgAt<string>(4);
                return new SignInWithPasswordOutcome(
                    OpStatus.Forbidden,
                    IdentityAuthFailure.InvalidCredentials,
                    string.Empty,
                    Guid.Empty,
                    Guid.Empty,
                    Guid.Empty,
                    string.Empty,
                    [],
                    [],
                    false,
                    string.Empty);
            });
        ServerConnectionGateway gateway = new(Substitute.For<IKnownHostStore>(), (_, _) => socket, sessionVault: new InMemorySessionTokenVault());
        PinnedServerEndpoint server = new()
        {
            HostKey = "chat.example.test:443",
            WebSocketUrl = "wss://chat.example.test/ws/",
            ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
        };

        PasswordSignInOutcome outcome = await gateway.SignInWithPasswordAsync(server, "acme", "me@example.test", "pw").ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        return Assert.IsType<string>(sent);
    }
}
