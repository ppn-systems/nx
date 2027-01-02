// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Identity.Organizations;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Application.Push;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Push;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Domain.Push;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Sessions;

[Collection("NxHostWebSocket")]
public sealed class PushDeviceWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private readonly InMemoryPushDeviceRegistry _devices = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57311/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-push-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        TestPbkdf2Config.EnsureFastIterations();


        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "push-ws",
            OrganizationName = "Push WS",
            OwnerEmail = "owner@push.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Test-Password-123!",
        }).ConfigureAwait(false);

        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 64,
        };

        ConnectionAuthThrottle authThrottle = new();
        ILogger logger = NullLogger.Instance;
        (_runtime, _wsUri) = await TestHost.StartAsync(port => TestHost.Build(
            Options(port),
            logger,
            realtime =>
            {
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime.Publisher, _time);
                MemberAccountService members = new(_store, _store, _store, _store, realtime.Publisher, _time, new InMemoryStorageObjectStore(), _devices, _store);
                OrganizationRbacService rbac = new(_store, _store, permissionResolver, realtime.Publisher, _time);
                IdentitySessionService service = new(
                    _store,
                    _store,
                    _store,
                    authThrottle,
                    permissionResolver,
                    realtime.Publisher,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    _devices,
                    _store);
                IdentityServices identity = new()
                {
                    Sessions = service,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };

                return new HostServices
                {
                    Identity = identity,
                    PushDevices = new PushDeviceService(_devices),
                };
            })).ConfigureAwait(false);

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
                // Ignore temp cleanup races.
            }
        }
    }

    [Fact]
    public async Task AuthenticatedMember_RegistersAndUnregisters_ThenSignOutInvalidatesSession()
    {
        SocketSession session = this.CreateClient();
        try
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await session.DeviceSessions.SignInWithPasswordAsync(
                "push-ws", "owner@push.vn", "Test-Password-123!", Guid.NewGuid(), "Phone").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);

            PushDeviceSocketClient client = new(session);
            (OpStatus status, Guid deviceId) = await client
                .RegisterPushDeviceAsync(PushDeviceProvider.Fcm, PushDevicePlatform.Android, "fcm-token-1", "com.nx.chat", "en-US")
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.NotEqual(Guid.Empty, deviceId);
            PushDeviceRecord row = Assert.Single(_devices.Rows);
            Assert.Equal(deviceId, row.Id);
            Assert.Equal(signIn.MemberId, row.MemberId.Value);
            Assert.Equal(signIn.OrganizationId, row.OrganizationId.Value);
            Assert.Equal(signIn.DeviceSessionId, row.DeviceSessionId);
            Assert.Equal(PushProvider.Fcm, row.Provider);
            Assert.Equal(PushPlatform.Android, row.Platform);
            Assert.Equal("en-US", row.Locale);
            Assert.True(_devices.IsActive(row.Id));

            // A refused combination surfaces as Invalid and stores nothing.
            (OpStatus bad, Guid badId) = await client
                .RegisterPushDeviceAsync(PushDeviceProvider.Wns, PushDevicePlatform.Android, "x", "com.nx.chat", "vi-VN")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Invalid, bad);
            Assert.Equal(Guid.Empty, badId);
            _ = Assert.Single(_devices.Rows);

            Assert.Equal(OpStatus.Ok, await client.UnregisterPushDeviceAsync(deviceId).ConfigureAwait(true));
            Assert.False(_devices.IsActive(Assert.Single(_devices.Rows).Id));

            // Re-registering the same token revives the row, then sign-out of the session invalidates it.
            (_, Guid again) = await client
                .RegisterPushDeviceAsync(PushDeviceProvider.Fcm, PushDevicePlatform.Android, "fcm-token-1", "com.nx.chat", "vi-VN")
                .ConfigureAwait(true);
            Assert.Equal(deviceId, again);
            Assert.True(_devices.IsActive(Assert.Single(_devices.Rows).Id));

            using PacketScope<SignOutSession> signOut = PacketFactory<SignOutSession>.Acquire();
            signOut.Value.AllDevices = false;
            try
            {
                using MutationResult result = await session.RequestAsync<MutationResult>(signOut.Value, timeoutMs: 3_000).ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, result.Status);
            }
            catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
            {
                // The server disconnects the signed-out session, which can race the reply.
            }

            Assert.False(_devices.IsActive(Assert.Single(_devices.Rows).Id));
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UnauthenticatedConnection_IsRefused()
    {
        SocketSession session = this.CreateClient();
        try
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            _ = await Assert.ThrowsAnyAsync<Exception>(
                () => session.PushDevices.RegisterPushDeviceAsync(PushDeviceProvider.Fcm, PushDevicePlatform.Android, "fcm-token-x", "com.nx.chat", "vi-VN")).ConfigureAwait(true);

            Assert.Empty(_devices.Rows);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Android,
            Build = "test-push",
        });
}
