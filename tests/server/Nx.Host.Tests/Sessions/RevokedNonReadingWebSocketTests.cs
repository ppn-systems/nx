// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using SignInWithPasswordOutcome = Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome;
using Xunit;

namespace Nx.Host.Tests.Sessions;

/// <summary>A revoked session does not stay open because a device stopped reading.</summary>
[Collection("NxHostWebSocket")]
public sealed class RevokedNonReadingWebSocketTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";

    // Far under the 30 s that Nalix gives one send, and above the 2 s of the notice and the closing handshake after it.
    private static readonly TimeSpan s_closedWithin = TimeSpan.FromSeconds(15);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private IRealtimePublisher? _realtime;
    private Uri _wsUri = new("ws://127.0.0.1/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-nonreading-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        TestPbkdf2Config.EnsureFastIterations();

        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "nonreading",
            OrganizationName = "Non Reading",
            OwnerEmail = "owner@nonreading.vn",
            OwnerDisplayName = "Owner",
            OwnerPassword = Password,
        }).ConfigureAwait(false);

        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 16,
        };

        ConnectionAuthThrottle authThrottle = new();
        (_runtime, _wsUri) = await TestHost.StartAsync(port => TestHost.Build(
            Options(port),
            NullLogger.Instance,
            realtime =>
            {
                _realtime = realtime.Publisher;
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime.Publisher, _time);

                return new HostServices
                {
                    Identity = new IdentityServices
                    {
                        Sessions = new IdentitySessionService(
                            _store,
                            _store,
                            _store,
                            authThrottle,
                            permissionResolver,
                            realtime.Publisher,
                            _time,
                            NullLogger<IdentitySessionService>.Instance,
                            new InMemoryPushDeviceRegistry(),
                            _store),
                        Members = new MemberAccountService(_store, _store, _store, _store, realtime.Publisher, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store),
                        Rbac = new OrganizationRbacService(_store, _store, permissionResolver, realtime.Publisher, _time),
                        PermissionResolver = permissionResolver,
                        OnConnectionRemoved = authThrottle.ClearConnection,
                    },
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
    public Task ARevokedDeviceThatDoesNotRead_IsClosedSoon()
        => this.WithAStalledDeviceAsync(async (held, stalled) =>
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            Task revoking = this.RevokeAsync(stalled);

            await this.UntilClosedAsync(held, elapsed).ConfigureAwait(true);
            await revoking.WaitAsync(s_closedWithin).ConfigureAwait(true);
        });

    [Fact]
    public Task ASecondDevice_IsToldAndClosed_WithoutWaitingForTheOneThatDoesNotRead()
        => this.WithAStalledDeviceAsync(async (held, stalled) =>
        {
            SocketSession healthy = this.Client(_wsUri);
            await using (healthy.ConfigureAwait(true))
            {
                _ = await SignInAsync(healthy).ConfigureAwait(true);
                TaskCompletionSource<SessionRevokeReason> told = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using IDisposable subscription = healthy.DeviceSessions.SubscribeSessionRevoked(r => told.TrySetResult(r));

                Stopwatch elapsed = Stopwatch.StartNew();
                Task revoking = this.RevokeAsync(stalled);

                // The stalled device signed in first: a loop over both would tell this one after the 2 s of the other's notice.
                Assert.Equal(SessionRevokeReason.AdminRevoked, await told.Task.WaitAsync(TimeSpan.FromMilliseconds(1_500)).ConfigureAwait(true));

                await this.UntilClosedAsync(held, elapsed).ConfigureAwait(true);
                await revoking.WaitAsync(s_closedWithin).ConfigureAwait(true);
            }
        });

    // Signs a device in through a relay, stops it reading and fills the buffers up to it before the test goes on.
    private async Task WithAStalledDeviceAsync(Func<IConnection, SignInWithPasswordOutcome, Task> test)
    {
        ByteCountingRelay relay = new((ushort)_wsUri.Port);
        await using (relay.ConfigureAwait(true))
        {
            SocketSession stalled = this.Client(relay.Uri);
            await using (stalled.ConfigureAwait(true))
            {
                SignInWithPasswordOutcome signIn = await SignInAsync(stalled).ConfigureAwait(true);
                IConnection held = Assert.Single(_runtime!.ConnectionHub.ListConnections());
                relay.StopReadingFromServer();
                Task stuck = await FillUntilASendWaitsAsync(held).ConfigureAwait(true);

                await test(held, signIn).ConfigureAwait(true);

                // The write that was stuck ends with the connection, one way or the other.
                _ = await Task.WhenAny(stuck).WaitAsync(s_closedWithin).ConfigureAwait(true);
            }
        }
    }

    private Task RevokeAsync(SignInWithPasswordOutcome member)
        => _realtime!.DisconnectMemberAsync(
            new OrganizationId(member.OrganizationId),
            new MemberId(member.MemberId),
            SessionRevokeReason.AdminRevoked,
            CancellationToken.None);

    private async Task UntilClosedAsync(IConnection held, Stopwatch elapsed)
    {
        while (!held.IsDisposed || _runtime!.ConnectionHub.ListConnections().Count != 0)
        {
            Assert.True(elapsed.Elapsed < s_closedWithin, $"Still open after {elapsed.Elapsed}.");
            await Task.Delay(20).ConfigureAwait(true);
        }
    }

    // Sends until one write does not end: the buffers between the server and the device are full.
    private static async Task<Task> FillUntilASendWaitsAsync(IConnection connection)
    {
        byte[] chunk = new byte[256 * 1024];
        for (int i = 0; i < 256; i++)
        {
            Task send = connection.Transport.SendAsync(chunk).AsTask();
            if (await Task.WhenAny(send, Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(false) != send)
            {
                return send;
            }

            await send.ConfigureAwait(false);
        }

        throw new InvalidOperationException("No send ever waited.");
    }

    private static async Task<SignInWithPasswordOutcome> SignInAsync(SocketSession session)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        SignInWithPasswordOutcome signIn = await session.DeviceSessions.SignInWithPasswordAsync(
            "nonreading", "owner@nonreading.vn", Password, Guid.NewGuid(), "Phone").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, signIn.Status);
        return signIn;
    }

    private SocketSession Client(Uri uri)
        => new(new SocketSessionOptions { WebSocketUri = uri, ServerPublicKeyHex = _serverPublicKeyHex });
}
