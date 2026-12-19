// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Identity;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identity;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Chat;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class OrgUnitWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private InMemoryChatStore _chat = null!;
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57370/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-orgunit-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");
        _chat = new InMemoryChatStore(_time);

        TestPbkdf2Config.EnsureFastIterations();
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "unit-org",
            OrganizationName = "Unit Org",
            OwnerEmail = "owner@unit.vn",
            OwnerDisplayName = "Unit Owner",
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
                OrganizationRbacService rbac = new(_store, _store, new MemberPermissionResolver(_store, _store, _store, realtime, _time), realtime, _time);
                IdentitySessionService service = new(
                    _store,
                    _store,
                    _store,
                    new MemberAccountService(_store, _store, _store, _store, realtime, _time),
                    authThrottle,
                    rbac,
                    realtime,
                    _time,
                    NullLogger<IdentitySessionService>.Instance);
                return (service, rbac, authThrottle.ClearConnection);
            },
            orgUnitFactory: realtime => new OrgUnitService(new InMemoryOrgUnitStore(_chat, _store), realtime, realtime, _time, NullLogger.Instance),
            chatFactory: realtime => ChatComposition.CreateChatRoomService(
                new ChatStores
                {
                    Rooms = _chat,
                    Timeline = _chat,
                    Labels = _chat,
                    Moderation = _chat,
                    Preferences = _chat,
                    Pins = _chat,
                    Reactions = _chat,
                    Search = _chat,
                    Board = _chat,
                    DirectMessagePolicy = _chat,
                    SendPrecheck = new InMemorySendPrecheckStore(_chat, _chat, _store),
                    Friendships = _chat,
                    Invitations = _chat,
                    Oversee = _chat,
                    Mutations = _chat,
                },
                _store,
                realtime,
                _time,
                NullLogger<ChatRoomService>.Instance));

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
    public async Task CreateAssignLeaveDelete_FlowsThroughManagedRoom()
    {
        SocketSession owner = this.CreateClient();
        SocketSession alice = this.CreateClient();
        try
        {
            await SignInAsync(owner, "owner@unit.vn", "Owner-Password-123!").ConfigureAwait(true);
            (OpStatus provStatus, Guid aliceId) = await owner
                .ProvisionMemberAsync("alice@unit.vn", "Alice", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);
            await SignInAsync(alice, "alice@unit.vn", "Temp-Password-123!").ConfigureAwait(true);

            ConcurrentQueue<ChatRoomListPush> pushes = new();
            using System.IDisposable sub = alice.SubscribeRoomListChanges(pushes.Enqueue);

            (OpStatus createStatus, Guid unitId, Guid roomId) = await owner
                .UpsertOrgUnitAsync(Guid.Empty, OrgUnitKind.Class, "Lớp 10A").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, createStatus);
            Assert.NotEqual(Guid.Empty, roomId);

            (OpStatus setStatus, int added, int removed) = await owner
                .SetOrgUnitMembersAsync(unitId, [aliceId]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, setStatus);
            Assert.Equal(1, added);
            Assert.Equal(0, removed);
            await WaitForAsync(() => HasPush(pushes, roomId, RoomListChangeKind.Joined)).ConfigureAwait(true);

            SyncRoomsOutcome synced = await alice.SyncRoomsAsync().ConfigureAwait(true);
            Assert.Contains(synced.Rooms, r => r.RoomId == roomId && r.ManagedUnitKind == OrgUnitKind.Class);

            OpStatus leave = await alice.LeaveRoomAsync(roomId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, leave);

            Assert.Equal(OpStatus.Ok, await owner.DeleteOrgUnitAsync(unitId).ConfigureAwait(true));
            await WaitForAsync(() => HasPush(pushes, roomId, RoomListChangeKind.RoomDeleted)).ConfigureAwait(true);

            (OpStatus listStatus, OrgUnitWire[] remaining) = await owner.ListOrgUnitsAsync().ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, listStatus);
            Assert.Empty(remaining);

            SyncRoomsOutcome after = await alice.SyncRoomsAsync().ConfigureAwait(true);
            Assert.DoesNotContain(after.Rooms, r => r.RoomId == roomId);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static bool HasPush(ConcurrentQueue<ChatRoomListPush> pushes, Guid roomId, RoomListChangeKind kind)
    {
        foreach (ChatRoomListPush p in pushes)
        {
            if (p.RoomId == roomId && p.ChangeKind == kind)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the realtime push.");
            await Task.Delay(25).ConfigureAwait(true);
        }
    }

    private static async Task SignInAsync(SocketSession session, string email, string password)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        Nx.Socket.Identity.SignInWithPasswordOutcome signIn = await session
            .SignInWithPasswordAsync("unit-org", email, password, Guid.NewGuid(), "Desktop")
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, signIn.Status);
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-orgunit",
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
