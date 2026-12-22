// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class ChangeServerTests : IAsyncLifetime
{
    private const string ConfiguredHostKey = "nx.example.com:443";
    private const string TypedHostKey = "chat.example.com:443";
    private static readonly string s_configuredKey = new('c', 64);
    private static readonly string s_observed = new('a', 64);
    private static readonly Guid s_member = Guid.Parse("11111111-1111-1111-1111-111111111111");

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
    public async Task ChangeServer_FromSignedOut_ReResolvesTrustForNewServer()
    {
        (AdminSession admin, _) = this.Create();
        await admin.StartAsync();
        Assert.Equal(AdminState.SignedOut, admin.State);

        admin.BeginChooseServer();
        Assert.Equal(AdminState.ChoosingServer, admin.State);
        ServerChoiceResult result = await admin.ChooseServerAsync("chat.example.com");

        Assert.Equal(ServerChoiceResult.Accepted, result);
        Assert.Equal(AdminState.ServerTrustRequired, admin.State);
        Assert.Equal(ServerTrustState.ConfirmationRequired, admin.Trust.State);
        Assert.Equal(0, this._factory.Created);
        _ = this._probe.Received(1).ProbeAsync(new Uri("wss://chat.example.com/ws/"), null, Arg.Any<CancellationToken>());

        await admin.ConfirmServerKeyAsync();

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Equal(s_observed, this._keys.Keys[TypedHostKey]);
    }

    [Fact]
    public async Task SessionOfServerA_IsNeverReadOrSentForServerB()
    {
        (AdminSession admin, ScopedInMemoryVault vault) = this.Create();
        await admin.StartAsync();
        vault.Put(ConfiguredHostKey, new VaultEntry("nxs_a", "acme", s_member.ToString(), "Owner"));

        admin.BeginChooseServer();
        _ = await admin.ChooseServerAsync("chat.example.com");
        await admin.ConfirmServerKeyAsync();

        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.Equal(0, this._factory.Created);
        Assert.Equal("nxs_a", vault.Peek(ConfiguredHostKey)!.Token);
        Assert.Null(vault.Peek(TypedHostKey));

        ISocketSession restored = SessionFactoryFake.NewSession();
        _ = restored.DeviceSessions.AuthenticateSessionAsync("nxs_a", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "nxs_a2",
                Guid.NewGuid(),
                s_member,
                Guid.NewGuid(),
                "Owner",
                ["owner"],
                ["*"])));
        this._factory.Enqueue(restored);

        admin.BeginChooseServer();
        await admin.UseConfiguredServerAsync();

        Assert.Equal(AdminState.SignedIn, admin.State);
        Assert.Equal(1, this._factory.Created);
        _ = restored.DeviceSessions.Received(1).AuthenticateSessionAsync("nxs_a", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SwitchWhileSignedIn_Throws()
    {
        (AdminSession admin, ScopedInMemoryVault vault) = this.Create();
        ISocketSession restored = SessionFactoryFake.NewSession();
        _ = restored.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok,
                IdentityAuthFailure.None,
                "nxs_rot",
                Guid.NewGuid(),
                s_member,
                Guid.NewGuid(),
                "Owner",
                ["owner"],
                ["*"])));
        this._factory.Enqueue(restored);
        vault.Put(ConfiguredHostKey, new VaultEntry("nxs_a", "acme", s_member.ToString(), "Owner"));

        await admin.StartAsync();

        Assert.Equal(AdminState.SignedIn, admin.State);
        _ = Assert.Throws<InvalidOperationException>(admin.BeginChooseServer);
    }

    [Fact]
    public async Task Cancel_RestoresPreviousState()
    {
        (AdminSession admin, _) = this.Create();
        await admin.StartAsync();

        admin.BeginChooseServer();
        admin.CancelChooseServer();

        Assert.Equal(AdminState.SignedOut, admin.State);
    }

    [Fact]
    public async Task InvalidInput_StaysInChoosingServer()
    {
        (AdminSession admin, _) = this.Create();
        await admin.StartAsync();

        admin.BeginChooseServer();
        ServerChoiceResult result = await admin.ChooseServerAsync("ws://example.com");

        Assert.Equal(ServerChoiceResult.Invalid, result);
        Assert.Equal(AdminState.ChoosingServer, admin.State);
        Assert.Equal(ConfiguredHostKey, admin.Selection.HostKey);
    }

    [Fact]
    public async Task UseConfiguredServer_RestoresDefaultAndClearsStore()
    {
        (AdminSession admin, _, InMemoryServerChoiceStore store) = this.CreateWithStore();
        await admin.StartAsync();
        admin.BeginChooseServer();
        _ = await admin.ChooseServerAsync("chat.example.com");
        Assert.NotNull(store.Value);

        admin.BeginChooseServer();
        await admin.UseConfiguredServerAsync();

        Assert.Null(store.Value);
        Assert.True(admin.Selection.IsConfiguredServer);
        Assert.Equal(AdminState.SignedOut, admin.State);
    }

    [Fact]
    public async Task ConfiguredOrganizationSlug_EmptyForTypedServer()
    {
        (AdminSession admin, _) = this.Create();
        await admin.StartAsync();
        Assert.Equal("acme", admin.ConfiguredOrganizationSlug);

        admin.BeginChooseServer();
        _ = await admin.ChooseServerAsync("chat.example.com");

        Assert.Equal(string.Empty, admin.ConfiguredOrganizationSlug);
    }

    private (AdminSession Admin, ScopedInMemoryVault Vault) Create()
    {
        (AdminSession admin, ScopedInMemoryVault vault, _) = this.CreateWithStore();
        return (admin, vault);
    }

    private (AdminSession Admin, ScopedInMemoryVault Vault, InMemoryServerChoiceStore Store) CreateWithStore()
    {
        ServerOptions options = new()
        {
            WebSocketUrl = "wss://nx.example.com/ws/",
            PublicKeyHex = s_configuredKey,
            OrganizationSlug = "acme",
        };
        InMemoryServerChoiceStore store = new();
        ServerSelection selection = ServerSelectionFixture.Create(options, store, "admin.example.com");
        ScopedInMemoryVault vault = new(selection);
        _ = this._probe.ProbeAsync(Arg.Any<Uri>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerKeyProbeResult(ServerProbeStatus.TofuConfirmationRequired, s_observed, TypedHostKey)));
        ServerTrust trust = new(options, selection, this._keys, this._probe, this._time);
        AdminSession admin = new(options, "admin.example.com", this._factory, vault, this._lock, this._time, trust);
        this._created.Add(admin);
        return (admin, vault, store);
    }
}
