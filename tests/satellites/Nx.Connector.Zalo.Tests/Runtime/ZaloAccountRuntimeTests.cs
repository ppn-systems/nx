// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Xunit;
using Zalo.Net.Contracts;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Tests.Runtime;

public sealed class ZaloAccountRuntimeTests : IDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IInboundEventStore _inboundEvents = Substitute.For<IInboundEventStore>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly IZaloClient _client = Substitute.For<IZaloClient>();
    private readonly FakeTimeProvider _time = new();
    private readonly ZaloRuntimeServices _services;

    public ZaloAccountRuntimeTests()
    {
        IZaloClientFactory factory = Substitute.For<IZaloClientFactory>();
        _ = factory.Create(Arg.Any<IWebProxy?>()).Returns(_client);
        _services = new ZaloRuntimeServices(
            _accounts,
            _protector,
            factory,
            _api,
            new ZaloInboundMapper(_inboundEvents, NullLogger.Instance, TestData.Recalls()),
            _time,
            NullLogger.Instance);

        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(_protector.Protect(_organization, _account, TestData.Material()));
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_organization, _account));
    }

    public void Dispose()
    {
        _protector.Dispose();
        _client.Dispose();
    }

    [Fact]
    public async Task SessionExpired_SetsNeedsRelogin_AndNeverLogsInAgain()
    {
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        this.ListenerRaises(new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.SessionExpired, null));
        ZaloAccountRuntime runtime = new(_services, _organization, _account, false);

        await RunToCompletionAsync(runtime).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(2));
        await Task.Yield();

        _ = _accounts.Received(1).SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.NeedsRelogin, "session_expired", Arg.Any<CancellationToken>());
        _ = _api.Received(1).LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>());
        Assert.True(runtime.Completion.IsCompleted);
        Assert.Null(runtime.Session);
    }

    [Fact]
    public async Task DuplicateConnection_SetsNeedsReloginWithReason()
    {
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        this.ListenerRaises(new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.DuplicateConnection, null));
        ZaloAccountRuntime runtime = new(_services, _organization, _account, false);

        await RunToCompletionAsync(runtime).ConfigureAwait(true);

        _ = _accounts.Received(1).SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.NeedsRelogin, "duplicate_connection", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshedSecretKey_IsPersistedEncrypted()
    {
        ZaloSessionMaterial refreshed = TestData.Material(secret: "REFRESHED-SECRET");
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(refreshed));
        this.ListenerRaises(new ZaloSessionStatusChanged("uid-1", ZaloConnectionStatus.SessionExpired, null));
        ZaloAccountRuntime runtime = new(_services, _organization, _account, false);

        await RunToCompletionAsync(runtime).ConfigureAwait(true);

        _ = _accounts.Received(1).SaveSessionMaterialAsync(
            _organization,
            _account,
            Arg.Is<byte[]>(blob => _protector.Unprotect(_organization, _account, blob).SecretKey == "REFRESHED-SECRET"),
            "uid-1",
            "Zalo shop",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnreadableMaterial_SetsNeedsRelogin_WithoutLoggingIn()
    {
        _ = _accounts.GetSessionMaterialAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(new byte[64]);
        ZaloAccountRuntime runtime = new(_services, _organization, _account, false);

        await RunToCompletionAsync(runtime).ConfigureAwait(true);

        _ = _accounts.Received(1).SetChannelAccountStateAsync(_organization, _account, ChannelAccountState.NeedsRelogin, "session_unreadable", Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().LoginWithSessionAsync(default!, default, default);
    }

    [Fact]
    public async Task RecallEvent_ThroughTheQueue_MarksTheMessage_AndTheNextMessageIsEnqueued()
    {
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        using JsonDocument body = JsonDocument.Parse("{\"globalMsgId\":42}");
        ZaloMessageEvent recall = TestData.Message("m-6") with { MsgType = "chat.undo", Content = body.RootElement.Clone() };
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _client.MessageReceived += Raise.Event<EventHandler<ZaloMessageEvent>>(_client, recall);
                _client.MessageReceived += Raise.Event<EventHandler<ZaloMessageEvent>>(_client, TestData.Message("m-7"));
                return Task.CompletedTask;
            });
        IChannelMessageStateStore states = Substitute.For<IChannelMessageStateStore>();
        ZaloRecallMarker marker = new(states, _time, NullLogger.Instance);
        await using ConfiguredAsyncDisposable scope = marker.ConfigureAwait(true);
        ZaloRuntimeServices services = _services with { Inbound = new ZaloInboundMapper(_inboundEvents, NullLogger.Instance, marker) };
        ZaloAccountRuntime runtime = new(services, _organization, _account, false);

        await RunToCompletionAsync(runtime).ConfigureAwait(true);

        _ = states.Received(1).RecallByProviderIdAsync(_organization, _account, "thread-1", "42", _time.GetUtcNow(), Arg.Any<CancellationToken>());
        _ = _inboundEvents.DidNotReceive().TryEnqueueInboundEventAsync(_organization, _account, "msg:m-6", Arg.Any<string>(), Arg.Any<CancellationToken>());
        _ = _inboundEvents.Received(1).TryEnqueueInboundEventAsync(_organization, _account, "msg:m-7", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MessageEvent_IsEnqueuedThroughTheQueue()
    {
        _ = _api.LoginWithSessionAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(TestData.Session(TestData.Material()));
        _ = _inboundEvents.TryEnqueueInboundEventAsync(_organization, _account, "msg:m-7", Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _client.MessageReceived += Raise.Event<EventHandler<ZaloMessageEvent>>(_client, TestData.Message("m-7"));
                return Task.CompletedTask;
            });
        ZaloAccountRuntime runtime = new(_services, _organization, _account, false);

        await RunToCompletionAsync(runtime).ConfigureAwait(true);

        _ = _inboundEvents.Received(1).TryEnqueueInboundEventAsync(_organization, _account, "msg:m-7", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private static async Task RunToCompletionAsync(ZaloAccountRuntime runtime)
    {
        runtime.Start();
        await runtime.Completion.WaitAsync(s_wait).ConfigureAwait(false);
        await runtime.DisposeAsync().ConfigureAwait(false);
    }

    private void ListenerRaises(ZaloSessionStatusChanged status)
        => _ = _client.RunWithReconnectAsync(Arg.Any<ZaloSessionMaterial>(), Arg.Any<IWebProxy?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                _client.StatusChanged += Raise.Event<EventHandler<ZaloSessionStatusChanged>>(_client, status);
                return Task.CompletedTask;
            });
}
