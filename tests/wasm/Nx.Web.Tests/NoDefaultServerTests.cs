// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common.Server;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class NoDefaultServerTests : IAsyncLifetime
{
    private const string TypedHostKey = "chat.example.com:443";
    private static readonly string s_observed = new('a', 64);

    private readonly InMemoryServerKeyStore _keys = new();
    private readonly IServerKeyProbe _probe = Substitute.For<IServerKeyProbe>();
    private readonly SessionFactoryFake _factory = new();
    private readonly RecordingLock _lock = new();
    private readonly FakeTimeProvider _time = new();
    private readonly List<AdminSession> _created = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task Start_NoDefaultAndNoChoice_OpensChooseServer()
    {
        AdminSession admin = this.Create(string.Empty, null);

        await admin.StartAsync();

        Assert.Equal(AdminState.ChoosingServer, admin.State);
        Assert.Equal(ServerConfigStatus.NoDefaultServer, admin.ConfigStatus);
        Assert.Equal(0, this._factory.Created);
        _ = await this._probe.DidNotReceiveWithAnyArgs().ProbeAsync(default!, default, default);
    }

    [Fact]
    public async Task Start_NoDefault_CancelDoesNothing()
    {
        AdminSession admin = this.Create(string.Empty, null);
        await admin.StartAsync();

        Assert.False(admin.CanCancelChooseServer);
        admin.CancelChooseServer();

        Assert.Equal(AdminState.ChoosingServer, admin.State);
    }

    [Fact]
    public async Task Start_NoDefault_ChosenServerThenProceedsToTrust()
    {
        AdminSession admin = this.Create(string.Empty, null);
        await admin.StartAsync();

        ServerChoiceResult result = await admin.ChooseServerAsync("chat.example.com");

        Assert.Equal(ServerChoiceResult.Accepted, result);
        Assert.Equal(AdminState.ServerTrustRequired, admin.State);
        _ = await this._probe.Received(1).ProbeAsync(
            Arg.Is<Uri>(u => u.ToString() == "wss://chat.example.com/ws/"), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_NoDefaultWithRememberedChoice_SkipsChooseScreen()
    {
        AdminSession admin = this.Create(string.Empty, "wss://chat.example.com/ws/");

        await admin.StartAsync();

        Assert.NotEqual(AdminState.ChoosingServer, admin.State);
        Assert.NotEqual(AdminState.ConfigurationError, admin.State);
        Assert.True(admin.State is AdminState.ServerTrustRequired or AdminState.SignedOut);
    }

    [Fact]
    public async Task Start_MalformedUrl_StillConfigurationError()
    {
        AdminSession admin = this.Create("ws://nx.example.com/ws/", null);

        await admin.StartAsync();

        Assert.Equal(AdminState.ConfigurationError, admin.State);
    }

    [Fact]
    public async Task UseConfiguredServer_WithoutConfigured_Throws()
    {
        AdminSession admin = this.Create(string.Empty, null);
        await admin.StartAsync();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => admin.UseConfiguredServerAsync());
    }

    private AdminSession Create(string url, string? stored)
    {
        ServerOptions options = new() { WebSocketUrl = url };
        InMemoryServerChoiceStore store = new() { Value = stored };
        ServerSelection selection = new(options, store, "admin.example.com");
        ScopedInMemoryVault vault = new(selection);
        _ = this._probe.ProbeAsync(Arg.Any<Uri>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerKeyProbeResult(ServerProbeStatus.TofuConfirmationRequired, s_observed, TypedHostKey)));
        ServerTrust trust = new(options, selection, this._keys, this._probe, this._time);
        AdminSession admin = new(options, "admin.example.com", this._factory, vault, this._lock, this._time, trust);
        this._created.Add(admin);
        return admin;
    }
}
