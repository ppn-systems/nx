// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Identity;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class IdentityConnectionRulesWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57361/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-rules-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        TestPbkdf2Config.EnsureFastIterations();
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "rules-organization",
            OrganizationName = "Rules Organization",
            OwnerEmail = "owner@rules.vn",
            OwnerDisplayName = "Admin Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(false);

        ConnectionAuthThrottle authThrottle = new();
        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        _runtime = Startup.BuildHost(
            options,
            NullLogger.Instance,
            realtime =>
            {
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime, _time);
                MemberAccountService members = new(_store, _store, _store, _store, realtime, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry());
                OrganizationRbacService rbac = new(_store, _store, permissionResolver, realtime, _time);
                IdentitySessionService service = new(
                    _store,
                    _store,
                    _store,
                    authThrottle,
                    permissionResolver,
                    realtime,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    _store);
                return new IdentityServices
                {
                    Sessions = service,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };
            },
            memberAdminFactory: realtime => new MemberAdminService(
                _store,
                _store,
                _store,
                new MemberPermissionResolver(_store, _store, _store, realtime, _time),
                realtime,
                _time,
                new InMemoryPushDeviceRegistry(),
                new InMemoryDataSubjectStore()));

        await _runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Ignore temp cleanup races on Windows.
            }
        }
    }

    [Fact]
    public async Task SignIn_OnAnAlreadyAuthenticatedConnection_IsRejectedWithConflict_AndNoSessionIsCreated()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await this.SignInOwnerAsync(owner).ConfigureAwait(true);
            (OpStatus provStatus, Guid aliceId) = await owner
                .Members.ProvisionMemberAsync("alice@rules.vn", "Alice", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            Nx.Socket.Identity.SignInWithPasswordOutcome second = await owner
                .DeviceSessions.SignInWithPasswordAsync("rules-organization", "alice@rules.vn", "Temp-Password-123!", Guid.NewGuid(), "Phone")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Conflict, second.Status);
            Assert.Equal(IdentityAuthFailure.InvalidRequest, second.Failure);
            Assert.True(string.IsNullOrEmpty(second.SessionToken));

            OrganizationRecord organization = (await _store.GetOrganizationBySlugAsync("rules-organization").ConfigureAwait(true))!;
            Assert.Empty(await _store.ListActiveDeviceSessionsAsync(organization.Id, new MemberId(aliceId), _time.GetUtcNow(), 10).ConfigureAwait(true));

            using PacketScope<ListOrganizationMembers> request = PacketFactory<ListOrganizationMembers>.Acquire();
            using ListOrganizationMembersReply still = await owner.RequestAsync<ListOrganizationMembersReply>(request.Value).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, still.Status);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AuthenticateSession_OnAnAlreadyAuthenticatedConnection_IsRejectedWithConflict_AndTheTokenIsNotRotated()
    {
        SocketSession owner = this.CreateClient();
        SocketSession alice = this.CreateClient();
        SocketSession fresh = this.CreateClient();
        try
        {
            await this.SignInOwnerAsync(owner).ConfigureAwait(true);
            _ = await owner
                .Members.ProvisionMemberAsync("alice@rules.vn", "Alice", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);

            Guid aliceDevice = Guid.NewGuid();
            Assert.True((await alice.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SignInWithPasswordOutcome aliceSignIn = await alice
                .DeviceSessions.SignInWithPasswordAsync("rules-organization", "alice@rules.vn", "Temp-Password-123!", aliceDevice, "Phone")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, aliceSignIn.Status);

            Nx.Socket.Identity.SessionAuthOutcome rejected = await owner
                .DeviceSessions.AuthenticateSessionAsync(aliceSignIn.SessionToken, aliceDevice)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Conflict, rejected.Status);
            Assert.Equal(IdentityAuthFailure.InvalidRequest, rejected.Failure);

            Assert.True((await fresh.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SessionAuthOutcome ok = await fresh
                .DeviceSessions.AuthenticateSessionAsync(aliceSignIn.SessionToken, aliceDevice)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, ok.Status);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await alice.DisposeAsync().ConfigureAwait(true);
            await fresh.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DisablingTheOriginalIdentity_StillDisconnectsTheConnection_AfterARejectedReauthentication()
    {
        SocketSession owner = this.CreateClient();
        SocketSession alice = this.CreateClient();
        try
        {
            await this.SignInOwnerAsync(owner).ConfigureAwait(true);
            (OpStatus provStatus, Guid aliceId) = await owner
                .Members.ProvisionMemberAsync("alice@rules.vn", "Alice", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);

            Assert.True((await alice.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SignInWithPasswordOutcome aliceSignIn = await alice
                .DeviceSessions.SignInWithPasswordAsync("rules-organization", "alice@rules.vn", "Temp-Password-123!", Guid.NewGuid(), "Phone")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, aliceSignIn.Status);

            Nx.Socket.Identity.SignInWithPasswordOutcome rebind = await alice
                .DeviceSessions.SignInWithPasswordAsync("rules-organization", "owner@rules.vn", "Owner-Password-123!", Guid.NewGuid(), "Phone")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Conflict, rebind.Status);

            TaskCompletionSource<SessionRevokeReason> revokedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = alice.Subscribe<SessionRevokedEvent>(pkt => _ = revokedTcs.TrySetResult(pkt.Reason));

            using PacketScope<SetMemberDisabled> request = PacketFactory<SetMemberDisabled>.Acquire();
            request.Value.TargetMemberId = aliceId;
            request.Value.Disabled = true;
            using MutationResult result = await owner.RequestAsync<MutationResult>(request.Value).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, result.Status);

            SessionRevokeReason reason = await revokedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(SessionRevokeReason.AccountDisabled, reason);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task RestoreOnAFreshConnection_WithTheTokenFromAnEarlierSignIn_Succeeds()
    {
        SocketSession first = this.CreateClient();
        SocketSession restored = this.CreateClient();
        try
        {
            Guid deviceId = Guid.NewGuid();
            Assert.True((await first.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SignInWithPasswordOutcome signIn = await first
                .DeviceSessions.SignInWithPasswordAsync("rules-organization", "owner@rules.vn", "Owner-Password-123!", deviceId, "Desktop")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);
            await first.DisposeAsync().ConfigureAwait(true);

            Assert.True((await restored.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SessionAuthOutcome auth = await restored
                .DeviceSessions.AuthenticateSessionAsync(signIn.SessionToken, deviceId)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, auth.Status);
            Assert.False(string.IsNullOrEmpty(auth.RotatedSessionToken));
        }
        finally
        {
            await first.DisposeAsync().ConfigureAwait(true);
            await restored.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SignInLockout_SurvivesReconnects_OverTheWire()
    {
        for (int i = 0; i < ConnectionAuthThrottle.MaxFailedAttemptsPerAccount; i++)
        {
            SocketSession attempt = this.CreateClient();
            try
            {
                Assert.True((await attempt.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
                Nx.Socket.Identity.SignInWithPasswordOutcome wrong = await attempt
                    .DeviceSessions.SignInWithPasswordAsync("rules-organization", "owner@rules.vn", "Wrong-Password-999!", Guid.NewGuid(), "Desktop")
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Unauthorized, wrong.Status);
            }
            finally
            {
                await attempt.DisposeAsync().ConfigureAwait(true);
            }
        }

        SocketSession locked = this.CreateClient();
        try
        {
            Assert.True((await locked.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SignInWithPasswordOutcome outcome = await locked
                .DeviceSessions.SignInWithPasswordAsync("rules-organization", "owner@rules.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.RateLimited, outcome.Status);
            Assert.Equal(IdentityAuthFailure.RateLimited, outcome.Failure);
        }
        finally
        {
            await locked.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UnknownOrganizationAndUnknownEmail_ReplyWithTheSameStatusAndFailureAsAWrongPassword()
    {
        (string Slug, string Email)[] attempts =
        [
            ("no-such-organization", "owner@rules.vn"),
            ("rules-organization", "nobody@rules.vn"),
            ("rules-organization", "owner@rules.vn"),
        ];

        foreach ((string slug, string email) in attempts)
        {
            SocketSession client = this.CreateClient();
            try
            {
                Assert.True((await client.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
                Nx.Socket.Identity.SignInWithPasswordOutcome outcome = await client
                    .DeviceSessions.SignInWithPasswordAsync(slug, email, "Wrong-Password-999!", Guid.NewGuid(), "Desktop")
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Unauthorized, outcome.Status);
                Assert.Equal(IdentityAuthFailure.InvalidCredentials, outcome.Failure);
            }
            finally
            {
                await client.DisposeAsync().ConfigureAwait(true);
            }
        }
    }

    private async Task SignInOwnerAsync(SocketSession owner)
    {
        Assert.True((await owner.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        Nx.Socket.Identity.SignInWithPasswordOutcome signIn = await owner
            .DeviceSessions.SignInWithPasswordAsync("rules-organization", "owner@rules.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop")
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, signIn.Status);
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-audit",
        });

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
