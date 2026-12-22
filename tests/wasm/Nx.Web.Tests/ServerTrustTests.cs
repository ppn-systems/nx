// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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

public sealed class ServerTrustTests : IAsyncLifetime
{
    private const string ServerKey = "nx.example.com:443";
    private static readonly string s_configured = new('c', 64);
    private static readonly string s_observed = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
    private static readonly string s_other = new('d', 64);

    private readonly InMemoryServerKeyStore _store = new();
    private readonly IServerKeyProbe _probe = Substitute.For<IServerKeyProbe>();
    private readonly SessionFactoryFake _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly RecordingLock _lock = new();
    private readonly FakeTimeProvider _time = new();
    private readonly System.Collections.Generic.List<AdminSession> _created = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task ConfiguredKey_Pinned_NoPromptNoProbeNoStoreRead()
    {
        ServerTrust trust = this.Trust(s_configured);

        await trust.ResolveAsync();

        Assert.Equal(ServerTrustState.Pinned, trust.State);
        Assert.Equal(s_configured, trust.EffectiveKeyHex);
        Assert.True(trust.UsesConfiguredKey);
        Assert.False(trust.WarnsAboutMissingKey);
        _ = this._probe.DidNotReceiveWithAnyArgs().ProbeAsync(default!, default, default);
        Assert.Equal(0, this._store.GetCount);
    }

    [Fact]
    public async Task MissingKey_WarnsAndRequiresConfirmation()
    {
        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        AdminSession admin = this.Session(string.Empty);

        await admin.StartAsync();

        Assert.Equal(AdminState.ServerTrustRequired, admin.State);
        Assert.Equal(ServerTrustState.ConfirmationRequired, admin.Trust.State);
        Assert.True(admin.Trust.WarnsAboutMissingKey);
        Assert.Equal(ServerKeyFingerprint.Format(s_observed), admin.Trust.Fingerprint);
        Assert.Equal("A1B2-C3D4-E5F6-0718-293A-4B5C", admin.Trust.Fingerprint);
        Assert.Equal("nx.example.com", admin.Trust.DisplayHost);
        _ = this._probe.Received(1).ProbeAsync(Arg.Any<Uri>(), null, Arg.Any<CancellationToken>());
        Assert.Equal(0, this._factory.Created);
        Assert.Empty(this._store.Keys);
    }

    [Fact]
    public async Task Confirm_StoresKeyAndConnectsPinned()
    {
        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        AdminSession admin = this.Session(string.Empty);
        await admin.StartAsync();
        Assert.Equal(0, this._factory.Created);

        await admin.ConfirmServerKeyAsync();

        Assert.Equal(s_observed, this._store.Keys[ServerKey]);
        Assert.Equal(s_observed, admin.Trust.EffectiveKeyHex);
        Assert.Equal(ServerTrustState.Pinned, admin.Trust.State);
        Assert.NotEqual(AdminState.ServerTrustRequired, admin.State);
        Assert.Equal(AdminState.SignedOut, admin.State);
        Assert.False(admin.Trust.NotRemembered);
        // The probe only ever observed; the pinned key is what the factory sees.
        _ = this._probe.Received(1).ProbeAsync(Arg.Any<Uri>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Confirm_ThenSignIn_CreatesExactlyOneSocketWithConfirmedKey()
    {
        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        string? keyAtCreate = null;
        AdminSession admin = this.Session(string.Empty, trust => keyAtCreate = trust.EffectiveKeyHex);
        await admin.StartAsync();
        Assert.Equal(0, this._factory.Created);
        await admin.ConfirmServerKeyAsync();
        Assert.Equal(0, this._factory.Created);

        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_signin", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", ["owner"], ["*"], false, string.Empty)));
        _ = session.DeviceSessions.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        this._factory.Enqueue(session);

        SignInResult result = await admin.SignInAsync("acme", "o@acme.vn", "secret", remember: false);

        Assert.True(result.IsOk);

        Assert.Equal(1, this._factory.Created);
        Assert.Equal(s_observed, keyAtCreate);
    }

    [Fact]
    public async Task Decline_NeverConnectsAndStoresNothing()
    {
        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        AdminSession admin = this.Session(string.Empty);
        await admin.StartAsync();

        admin.DeclineServerKey();

        Assert.Equal(AdminState.ServerTrustRequired, admin.State);
        Assert.Equal(ServerTrustState.Declined, admin.Trust.State);
        Assert.Equal(string.Empty, admin.Trust.PendingKeyHex);
        Assert.Equal(string.Empty, admin.Trust.EffectiveKeyHex);
        Assert.Empty(this._store.Keys);
        Assert.Equal(0, this._store.SaveCount);
        Assert.Equal(0, this._factory.Created);
    }

    [Fact]
    public async Task StoredKey_ReusedWithoutPrompt()
    {
        _ = await this._store.SaveAsync(ServerKey, s_observed);
        this.ProbeReturns(ServerProbeStatus.TrustedPinned, s_observed);
        AdminSession admin = this.Session(string.Empty);

        await admin.StartAsync();

        _ = this._probe.Received(1).ProbeAsync(Arg.Any<Uri>(), s_observed, Arg.Any<CancellationToken>());
        Assert.Equal(ServerTrustState.Pinned, admin.Trust.State);
        Assert.Equal(s_observed, admin.Trust.EffectiveKeyHex);
        Assert.Equal(AdminState.SignedOut, admin.State);
    }

    [Fact]
    public async Task StoredKey_ChangedOnServer_IsMismatchNotPrompt()
    {
        _ = await this._store.SaveAsync(ServerKey, s_observed);
        this.ProbeReturns(ServerProbeStatus.HostKeyMismatch, string.Empty);
        AdminSession admin = this.Session(string.Empty);
        bool prompted = false;
        admin.Changed += () => prompted |= admin.Trust.State == ServerTrustState.ConfirmationRequired;

        await admin.StartAsync();

        Assert.Equal(AdminState.ServerTrustRequired, admin.State);
        Assert.Equal(ServerTrustState.Mismatch, admin.Trust.State);
        Assert.Equal(s_observed, this._store.Keys[ServerKey]);
        Assert.Equal(1, this._store.SaveCount);
        Assert.Equal(0, this._factory.Created);
        Assert.False(prompted);
        Assert.Equal(string.Empty, admin.Trust.PendingKeyHex);

        // Retrying or confirming never turns a mismatch into a prompt.
        await admin.RetryServerProbeAsync();
        await admin.ConfirmServerKeyAsync();
        Assert.Equal(ServerTrustState.Mismatch, admin.Trust.State);
        Assert.Equal(s_observed, this._store.Keys[ServerKey]);
        Assert.Equal(0, this._factory.Created);
    }

    [Fact]
    public async Task StoredKey_NetworkError_KeepsStoredKeyAndPins()
    {
        _ = await this._store.SaveAsync(ServerKey, s_observed);
        this.ProbeReturns(ServerProbeStatus.NetworkError, string.Empty);
        AdminSession admin = this.Session(string.Empty);

        await admin.StartAsync();

        Assert.Equal(ServerTrustState.Pinned, admin.Trust.State);
        Assert.Equal(s_observed, admin.Trust.EffectiveKeyHex);
        Assert.Equal(s_observed, this._store.Keys[ServerKey]);
    }

    [Fact]
    public async Task Forget_FromMismatch_ThenPromptsAgain()
    {
        _ = await this._store.SaveAsync(ServerKey, s_observed);
        _ = this._probe.ProbeAsync(Arg.Any<Uri>(), s_observed, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerKeyProbeResult(ServerProbeStatus.HostKeyMismatch, string.Empty, ServerKey)));
        _ = this._probe.ProbeAsync(Arg.Any<Uri>(), null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerKeyProbeResult(ServerProbeStatus.TofuConfirmationRequired, s_other, ServerKey)));
        AdminSession admin = this.Session(string.Empty);
        await admin.StartAsync();
        Assert.Equal(ServerTrustState.Mismatch, admin.Trust.State);

        await admin.ForgetServerAsync();

        Assert.Empty(this._store.Keys);
        Assert.Equal(ServerTrustState.ConfirmationRequired, admin.Trust.State);
        Assert.Equal(s_other, admin.Trust.PendingKeyHex);
        Assert.Equal(AdminState.ServerTrustRequired, admin.State);
        Assert.Equal(0, this._factory.Created);
    }

    [Fact]
    public async Task Forget_NotAllowedWhenKeyIsConfigured()
    {
        _ = await this._store.SaveAsync(ServerKey, s_observed);
        ServerTrust trust = this.Trust(s_configured);
        await trust.ResolveAsync();

        await trust.ForgetAsync();

        Assert.Equal(s_observed, this._store.Keys[ServerKey]);
        Assert.Equal(ServerTrustState.Pinned, trust.State);
        Assert.Equal(s_configured, trust.EffectiveKeyHex);
    }

    [Fact]
    public async Task ConfigureKeyWins_OverStoredKey()
    {
        _ = await this._store.SaveAsync(ServerKey, s_observed);
        int savesBefore = this._store.SaveCount;
        ServerTrust trust = this.Trust(s_configured);

        await trust.ResolveAsync();

        Assert.Equal(s_configured, trust.EffectiveKeyHex);
        Assert.Equal(0, this._store.GetCount);
        Assert.Equal(savesBefore, this._store.SaveCount);
        Assert.Equal(s_observed, this._store.Keys[ServerKey]);
        _ = this._probe.DidNotReceiveWithAnyArgs().ProbeAsync(default!, default, default);
    }

    [Fact]
    public async Task SignOut_DoesNotClearStoredServerKey()
    {
        _ = await this._store.SaveAsync(ServerKey, s_observed);

        await this._vault.ClearAsync();

        Assert.Equal(s_observed, this._store.Keys[ServerKey]);
    }

    [Fact]
    public async Task StorageRefused_PinsForThisLoadAndFlagsNotRemembered()
    {
        this._store.RefuseWrites = true;
        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        AdminSession admin = this.Session(string.Empty);
        await admin.StartAsync();

        await admin.ConfirmServerKeyAsync();

        Assert.Equal(ServerTrustState.Pinned, admin.Trust.State);
        Assert.Equal(s_observed, admin.Trust.EffectiveKeyHex);
        Assert.True(admin.Trust.NotRemembered);
        Assert.Empty(this._store.Keys);
    }

    [Fact]
    public async Task MissingKey_ServerUnreachable_IsUnreachableAndRetryRecovers()
    {
        this.ProbeReturns(ServerProbeStatus.NetworkError, string.Empty);
        AdminSession admin = this.Session(string.Empty);
        await admin.StartAsync();
        Assert.Equal(ServerTrustState.Unreachable, admin.Trust.State);
        Assert.Equal(AdminState.ServerTrustRequired, admin.State);

        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        await admin.RetryServerProbeAsync();

        Assert.Equal(ServerTrustState.ConfirmationRequired, admin.Trust.State);
    }

    [Fact]
    public async Task ConfiguredKey_AppliesOnlyToConfiguredServer()
    {
        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        ServerOptions options = this.Options(s_configured);
        ServerSelection selection = ServerSelectionFixture.Create(options);
        ServerTrust trust = new(options, selection, this._store, this._probe, this._time);
        _ = await selection.TryChooseAsync("chat.example.com");

        await trust.ResolveAsync();

        Assert.Equal(ServerTrustState.ConfirmationRequired, trust.State);
        Assert.False(trust.UsesConfiguredKey);
        Assert.Equal(string.Empty, trust.EffectiveKeyHex);
        Assert.Equal(s_observed, trust.PendingKeyHex);
        _ = this._probe.Received(1).ProbeAsync(new Uri("wss://chat.example.com/ws/"), null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ConfiguredKey_StillWins_AfterReturningToConfiguredServer()
    {
        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        ServerOptions options = this.Options(s_configured);
        ServerSelection selection = ServerSelectionFixture.Create(options);
        ServerTrust trust = new(options, selection, this._store, this._probe, this._time);
        _ = await selection.TryChooseAsync("chat.example.com");
        await trust.ResolveAsync();

        await selection.ResetToConfiguredAsync();
        await trust.ResetAsync();
        await trust.ResolveAsync();

        Assert.Equal(ServerTrustState.Pinned, trust.State);
        Assert.True(trust.UsesConfiguredKey);
        Assert.Equal(s_configured, trust.EffectiveKeyHex);
    }

    [Fact]
    public async Task StoredKeys_AreKeyedPerHostKey()
    {
        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        ServerOptions options = this.Options(string.Empty);
        ServerSelection selection = ServerSelectionFixture.Create(options);
        ServerTrust trust = new(options, selection, this._store, this._probe, this._time);
        await trust.ResolveAsync();
        await trust.ConfirmAsync();

        _ = await selection.TryChooseAsync("chat.example.com");
        await trust.ResetAsync();
        await trust.ResolveAsync();

        Assert.Equal(ServerTrustState.ConfirmationRequired, trust.State);
        Assert.Equal(s_observed, this._store.Keys[ServerKey]);
        Assert.DoesNotContain("chat.example.com:443", this._store.Keys.Keys);
    }

    [Fact]
    public async Task Reset_ClearsPendingAndEffectiveKey()
    {
        this.ProbeReturns(ServerProbeStatus.TofuConfirmationRequired, s_observed);
        ServerTrust trust = this.Trust(string.Empty);
        await trust.ResolveAsync();
        Assert.Equal(s_observed, trust.PendingKeyHex);

        await trust.ResetAsync();

        Assert.Equal(string.Empty, trust.PendingKeyHex);
        Assert.Equal(string.Empty, trust.EffectiveKeyHex);
        Assert.False(trust.NotRemembered);
        Assert.NotEqual(ServerTrustState.Pinned, trust.State);
    }

    private void ProbeReturns(ServerProbeStatus status, string key)
        => this._probe.ProbeAsync(Arg.Any<Uri>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ServerKeyProbeResult(status, key, ServerKey)));

    private ServerOptions Options(string key)
        => new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = key, OrganizationSlug = "acme" };

    private ServerTrust Trust(string key)
    {
        ServerOptions options = this.Options(key);
        return new(options, ServerSelectionFixture.Create(options), this._store, this._probe, this._time);
    }

    private AdminSession Session(string key, Action<ServerTrust>? onCreate = null)
    {
        ServerOptions options = this.Options(key);
        ServerTrust trust = new(options, ServerSelectionFixture.Create(options), this._store, this._probe, this._time);
        ISocketSessionFactory factory = onCreate is null ? this._factory : new RecordingFactory(this._factory, () => onCreate(trust));
        AdminSession admin = new(options, "admin.example.com", factory, this._vault, this._lock, this._time, trust);
        this._created.Add(admin);
        return admin;
    }

    private sealed class RecordingFactory(SessionFactoryFake inner, Action onCreate) : ISocketSessionFactory
    {
        public ISocketSession Create()
        {
            onCreate();
            return inner.Create();
        }
    }
}
