// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Abstractions.Identity;
using Nx.Application.Identity;
using Nx.Application.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Nx.Socket.Storage;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class StorageUnavailableWebSocketTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57312/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-storage-off-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        TestPbkdf2Config.EnsureFastIterations();

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "storage-off",
            OrganizationName = "Storage Off",
            OwnerEmail = "owner@storage.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = "Test-Password-123!",
        }).ConfigureAwait(false);

        HostOptions options = new()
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
        _runtime = Startup.BuildHost(
            options,
            logger,
            realtime =>
            {
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime, _time);
                MemberAccountService members = new(_store, _store, _store, _store, realtime, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store);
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
            storageService: new UnavailableStorageService());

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
                // Ignore temp cleanup races.
            }
        }
    }

    [Fact]
    public async Task AuthenticatedMember_GetsUnavailableForEveryStorageRequest()
    {
        SocketSession session = this.CreateClient();
        try
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.SignInWithPasswordOutcome signIn = await session.DeviceSessions.SignInWithPasswordAsync(
                "storage-off", "owner@storage.vn", "Test-Password-123!", Guid.NewGuid(), "Phone").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);

            ObjectUploadTicketOutcome upload = await session.Storage.RequestObjectUploadAsync(
                StorageObjectPurpose.ChatAttachment, Guid.NewGuid(), "file.png", "image/png", 10).ConfigureAwait(true);
            Assert.Equal(OpStatus.Unavailable, upload.Status);
            Assert.Equal(Guid.Empty, upload.ObjectId);
            Assert.Empty(upload.PresignTicket);

            Assert.Equal(OpStatus.Unavailable, await session.Storage.CompleteObjectUploadAsync(Guid.NewGuid()).ConfigureAwait(true));

            ObjectDownloadTicketOutcome download = await session.Storage.RequestObjectDownloadAsync(Guid.NewGuid()).ConfigureAwait(true);
            Assert.Equal(OpStatus.Unavailable, download.Status);
            Assert.Equal(Guid.Empty, download.ObjectId);
            Assert.Empty(download.PresignTicket);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UnauthenticatedConnection_GetsUnauthorizedForEveryStorageRequest()
    {
        await this.AssertUnauthorizedAsync(session => session.Storage.RequestObjectUploadAsync(
            StorageObjectPurpose.ChatAttachment, Guid.NewGuid(), "file.png", "image/png", 10)).ConfigureAwait(true);
        await this.AssertRefusedMutationAsync(session => session.Storage.CompleteObjectUploadAsync(Guid.NewGuid())).ConfigureAwait(true);
        await this.AssertUnauthorizedAsync(session => session.Storage.RequestObjectDownloadAsync(Guid.NewGuid())).ConfigureAwait(true);
    }

    // The pipeline refuses the connection before the storage service is reached, so no reply packet is produced.
    // Each request uses its own connection because repeated refusals on one connection are throttled.
    private async Task AssertUnauthorizedAsync(Func<SocketSession, Task> request)
    {
        SocketSession session = this.CreateClient();
        try
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            RequestRejectedException rejection = await Assert.ThrowsAsync<RequestRejectedException>(() => request(session)).ConfigureAwait(true);
            Assert.Equal(ProtocolReason.UNAUTHORIZED, rejection.Reason);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
    }

    // The same refusal of a mutation: its caller gets the status instead of the rejection.
    private async Task AssertRefusedMutationAsync(Func<SocketSession, Task<OpStatus>> mutation)
    {
        SocketSession session = this.CreateClient();
        try
        {
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Assert.Equal(OpStatus.Forbidden, await mutation(session).ConfigureAwait(true));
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
            Build = "test-storage-off",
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
