// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Services.Connection;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Nx.Socket.Sessions;
using Nx.Socket.Sessions.Abstractions;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Onboarding;
using Xunit;

namespace Nx.UI.Tests.Connection;

/// <summary>From the transport to the text the sign-in screen shows, one test per reason a sign-in can fail.</summary>
// Sets something the whole process shares: the "Headless" collection runs while no other test does.
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
[SuppressMessage(
    "Usage",
    "CA2213:Disposable fields should be disposed",
    Justification = "The socket is an NSubstitute double.")]
public sealed class SignInFailureTextTests : IDisposable
{
    private const string ServerKey = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private static readonly Guid s_member = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
    private static readonly Guid s_organization = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private readonly string? _previousDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
    private readonly string _dataHome = Path.Combine(Path.GetTempPath(), "nx-sign-in-text-" + Guid.NewGuid().ToString("N"));
    private readonly ISocketSession _socket = NewSocket();
    private readonly InMemorySessionTokenVault _vault = new();
    private readonly LocalizationService _loc = new();

    public SignInFailureTextTests() => Environment.SetEnvironmentVariable("XDG_DATA_HOME", _dataHome);

    [Theory]
    [InlineData(OpStatus.RateLimited, "ErrorSignInRateLimitedMessage")]
    [InlineData(OpStatus.Unavailable, "ErrorSignInServerBusyMessage")]
    [InlineData(OpStatus.Fault, "ErrorSignInServerBusyMessage")]
    [InlineData(OpStatus.Invalid, "ErrorSignInFailedMessage")]
    public async Task Reply_ShowsItsOwnText(OpStatus status, string key)
    {
        this.ArrangeReply(status);

        await this.AssertShowsAsync(key).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(ProtocolReason.RATE_LIMITED, "ErrorSignInRateLimitedMessage")]
    [InlineData(ProtocolReason.OVERLOADED, "ErrorSignInServerBusyMessage")]
    [InlineData(ProtocolReason.FORBIDDEN, "ErrorSignInFailedMessage")]
    public async Task RefusedSignInRequest_ShowsTheTextOfItsStatus(ProtocolReason reason, string key)
    {
        _ = this.SignInCall().ThrowsAsync(Refusal(reason));

        await this.AssertShowsAsync(key).ConfigureAwait(true);
    }

    [Fact]
    public async Task RefusedHello_ShowsTheTextOfItsStatus()
    {
        _ = _socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).ThrowsAsync(Refusal(ProtocolReason.RATE_LIMITED));

        await this.AssertShowsAsync("ErrorSignInRateLimitedMessage").ConfigureAwait(true);
    }

    [Fact]
    public async Task OldApplication_AsksForAnUpdate()
    {
        _ = _socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(new WireHelloOutcome(WireHelloStatus.VersionMismatch, 9));

        await this.AssertShowsAsync("ErrorSignInUpdateRequiredMessage").ConfigureAwait(true);
    }

    [Fact]
    public async Task ServerThatCannotBeReached_ShowsTheNetworkText()
    {
        _ = _socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("connect"));

        await this.AssertShowsAsync("ErrorNetworkDefaultMessage").ConfigureAwait(true);
    }

    [Fact]
    public async Task RequestThatGetsNoAnswer_ShowsTheNetworkText()
    {
        _ = this.SignInCall().ThrowsAsync(new TimeoutException("no reply"));

        await this.AssertShowsAsync("ErrorNetworkDefaultMessage").ConfigureAwait(true);
    }

    [Fact]
    public async Task ConnectionThatDropsDuringTheSignIn_ShowsTheNetworkText()
    {
        // The socket client cancels a pending request when the connection drops, without the caller cancelling.
        _ = this.SignInCall().ThrowsAsync(new OperationCanceledException());

        await this.AssertShowsAsync("ErrorNetworkDefaultMessage").ConfigureAwait(true);
    }

    [Fact]
    public async Task DeviceIdThatCannotBeRead_IsNotCalledUnreachable()
    {
        ISessionTokenVault vault = Substitute.For<ISessionTokenVault>();
        _ = vault.GetOrCreateDeviceIdAsync(Arg.Any<CancellationToken>()).Returns<Guid>(_ => throw new IOException("locked"));

        await this.AssertShowsAsync("ErrorDeviceStorageMessage", vault).ConfigureAwait(true);
    }

    [Fact]
    public async Task DeviceFailureAfterTheServerAccepted_LeavesNoSignInBehind()
    {
        this.ArrangeReply(OpStatus.Ok);
        _ = _socket.Compliance.Returns(_ => throw new IOException("device"));

        await this.AssertShowsAsync("ErrorSignInFailedMessage").ConfigureAwait(true);

        Assert.Null(await _vault.ReadMostRecentAsync().ConfigureAwait(true));
        _ = await _socket.DeviceSessions.Received(1).SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("ErrorSignInRateLimitedMessage")]
    [InlineData("ErrorSignInServerBusyMessage")]
    [InlineData("ErrorSignInUpdateRequiredMessage")]
    [InlineData("ErrorSignInFailedMessage")]
    [InlineData("ErrorDeviceStorageMessage")]
    [InlineData("ErrorDeviceStorageTitle")]
    public void NewText_ExistsInBothLanguages(string key)
    {
        string vietnamese = _loc.Get(key);
        _loc.Locale = AppLocale.English;
        string english = _loc.Get(key);

        Assert.NotEqual(key, vietnamese);
        Assert.NotEqual(key, english);
        Assert.NotEqual(vietnamese, english);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", _previousDataHome);
        if (Directory.Exists(_dataHome))
        {
            try
            {
                Directory.Delete(_dataHome, recursive: true);
            }
            catch (IOException)
            {
                // A still-closing SQLite handle must not fail the test run.
            }
        }
    }

    private static RequestRejectedException Refusal(ProtocolReason reason)
        => new(reason, ProtocolAdvice.NONE, 0x0101, 1, TimeSpan.Zero, 0);

    private static ISocketSession NewSocket()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.IsNegotiated.Returns(true);
        _ = socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(new WireHelloOutcome(WireHelloStatus.Ok, 0));
        _ = socket.DeviceSessions.SignOutSessionAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        return socket;
    }

    private Task<SignInWithPasswordOutcome> SignInCall()
        => _socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

    private void ArrangeReply(OpStatus status)
        => _ = this.SignInCall().Returns(new SignInWithPasswordOutcome(
            status,
            IdentityAuthFailure.None,
            status == OpStatus.Ok ? "issued-token" : string.Empty,
            s_organization,
            s_member,
            Guid.CreateVersion7(),
            "Tôi",
            ["member"],
            [],
            false,
            string.Empty));

    private async Task AssertShowsAsync(string key, ISessionTokenVault? vault = null)
    {
        ServerConnectionGateway gateway = new(Substitute.For<IKnownHostStore>(), (_, _) => _socket, new FakeTimeProvider(), sessionVault: vault ?? _vault);
        ChooseServerViewModel viewModel = new(gateway, _loc, static _ => Task.CompletedTask, null, static () => { })
        {
            PinnedServer = new() { HostKey = "chat.example.test:443", WebSocketUrl = "wss://chat.example.test/ws/", ServerPublicKeyHex = ServerKey },
            OrganizationSlugInput = "acme",
            EmailInput = "me@example.test",
            PasswordInput = "pw",
        };

        await viewModel.SignInPasswordCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(viewModel.HasError);
        Assert.Equal(_loc.Get(key), viewModel.ErrorMessage);
    }
}
