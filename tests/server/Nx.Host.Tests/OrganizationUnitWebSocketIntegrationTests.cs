// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Units;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Chat;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class OrganizationUnitWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private InMemoryChatStore _chat = null!;
    private CountingOrganizationUnitStore _units = null!;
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
            OrganizationSlug = "unit-organization",
            OrganizationName = "Unit Organization",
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
            organizationUnitFactory: realtime =>
            {
                _units = new CountingOrganizationUnitStore(new InMemoryOrganizationUnitStore(_chat, _store));
                return new OrganizationUnitService(_units, realtime, realtime, _time, NullLogger.Instance);
            },
            chatFactory: (realtime, presence) => ChatComposition.CreateChatServices(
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
                NullLogger.Instance,
                new InMemoryStorageObjectStore(),
                presence,
                new ChatReceiptsSettingCache(_store, _time, ChatReceiptsSettingCache.DefaultTimeToLive)));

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
                .Members.ProvisionMemberAsync("alice@unit.vn", "Alice", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);
            await SignInAsync(alice, "alice@unit.vn", "Temp-Password-123!").ConfigureAwait(true);

            ConcurrentQueue<ChatRoomListPush> pushes = new();
            using System.IDisposable sub = alice.Rooms.SubscribeRoomListChanges(pushes.Enqueue);

            (OpStatus createStatus, Guid unitId, Guid roomId) = await owner
                .Units.UpsertOrganizationUnitAsync(Guid.Empty, OrganizationUnitKind.Class, "Lớp 10A").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, createStatus);
            Assert.NotEqual(Guid.Empty, roomId);

            (OpStatus setStatus, int added, int removed) = await owner
                .Units.SetOrganizationUnitMembersAsync(unitId, [aliceId]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, setStatus);
            Assert.Equal(1, added);
            Assert.Equal(0, removed);
            await WaitForAsync(() => HasPush(pushes, roomId, RoomListChangeKind.Joined)).ConfigureAwait(true);

            SyncRoomsOutcome synced = await alice.Rooms.SyncRoomsAsync().ConfigureAwait(true);
            Assert.Contains(synced.Rooms, r => r.RoomId == roomId && r.ManagedUnitKind == OrganizationUnitKind.Class);

            OpStatus leave = await alice.Rooms.LeaveRoomAsync(roomId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, leave);

            Assert.Equal(OpStatus.Ok, await owner.Units.DeleteOrganizationUnitAsync(unitId).ConfigureAwait(true));
            await WaitForAsync(() => HasPush(pushes, roomId, RoomListChangeKind.RoomDeleted)).ConfigureAwait(true);

            (OpStatus listStatus, OrganizationUnitWire[] remaining) = await owner.Units.ListOrganizationUnitsAsync().ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, listStatus);
            Assert.Empty(remaining);

            SyncRoomsOutcome after = await alice.Rooms.SyncRoomsAsync().ConfigureAwait(true);
            Assert.DoesNotContain(after.Rooms, r => r.RoomId == roomId);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetOrganizationUnitMembers_AboveWireCap_IsRejectedBeforeHandler_StoreNeverCalled()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner, "owner@unit.vn", "Owner-Password-123!").ConfigureAwait(true);
            (OpStatus createStatus, Guid unitId, _) = await owner.Units.UpsertOrganizationUnitAsync(Guid.Empty, OrganizationUnitKind.Class, "Cap").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, createStatus);

            Guid[] tooMany = new Guid[SetOrganizationUnitMembers.MaxMemberIds + 1];
            for (int i = 0; i < tooMany.Length; i++)
            {
                tooMany[i] = Guid.NewGuid();
            }

            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
            // The dispatcher answers a FAIL directive (MALFORMED_PACKET), never a SetOrganizationUnitMembersReply, so the request cannot complete normally.
            Exception? failure = await Record.ExceptionAsync(() => owner.Units.SetOrganizationUnitMembersAsync(unitId, tooMany, cts.Token)).ConfigureAwait(true);
            bool gotReply = failure is null;

            Assert.False(gotReply, "An oversized request must not produce a SetOrganizationUnitMembersReply.");
            Assert.Equal(0, _units.SetCalls);

            (OpStatus status, int added, int _) = await owner.Units.SetOrganizationUnitMembersAsync(unitId, [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Invalid, status);
            Assert.Equal(0, added);
            Assert.Equal(1, _units.SetCalls);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetOrganizationUnitMembers_ExactlyMax_PassesValidator()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner, "owner@unit.vn", "Owner-Password-123!").ConfigureAwait(true);
            (_, Guid unitId, _) = await owner.Units.UpsertOrganizationUnitAsync(Guid.Empty, OrganizationUnitKind.Class, "Max").ConfigureAwait(true);

            Guid[] atMax = new Guid[SetOrganizationUnitMembers.MaxMemberIds];
            for (int i = 0; i < atMax.Length; i++)
            {
                atMax[i] = Guid.NewGuid();
            }

            (OpStatus status, _, _) = await owner.Units.SetOrganizationUnitMembersAsync(unitId, atMax).ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, status);
            Assert.Equal(1, _units.SetCalls);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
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
            .DeviceSessions.SignInWithPasswordAsync("unit-organization", email, password, Guid.NewGuid(), "Desktop")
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

/// <summary>Delegating organization-unit store that counts <see cref="IOrganizationUnitStore.SetUnitMembersAsync"/> calls.</summary>
internal sealed class CountingOrganizationUnitStore(IOrganizationUnitStore inner) : IOrganizationUnitStore
{
    private int _setCalls;

    public int SetCalls => Volatile.Read(ref this._setCalls);

    public Task<IReadOnlyList<OrganizationUnitRecord>> ListUnitsAsync(OrganizationId organizationId, CancellationToken ct = default)
        => inner.ListUnitsAsync(organizationId, ct);

    public Task<(OpStatus Status, IReadOnlyList<MemberId> MemberIds)> ListUnitMembersAsync(OrganizationId organizationId, Guid unitId, CancellationToken ct = default)
        => inner.ListUnitMembersAsync(organizationId, unitId, ct);

    public Task<OrganizationUnitMutationOutcome> CreateUnitAsync(OrganizationId organizationId, MemberId actorId, OrganizationUnitKind kind, string name, DateTimeOffset nowUtc, CancellationToken ct = default)
        => inner.CreateUnitAsync(organizationId, actorId, kind, name, nowUtc, ct);

    public Task<OrganizationUnitMutationOutcome> RenameUnitAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, string name, DateTimeOffset nowUtc, CancellationToken ct = default)
        => inner.RenameUnitAsync(organizationId, actorId, unitId, name, nowUtc, ct);

    public Task<OrganizationUnitMutationOutcome> SetUnitMembersAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, IReadOnlyList<MemberId> desiredMemberIds, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref this._setCalls);
        return inner.SetUnitMembersAsync(organizationId, actorId, unitId, desiredMemberIds, nowUtc, ct);
    }

    public Task<OrganizationUnitMutationOutcome> DeleteUnitAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, DateTimeOffset nowUtc, CancellationToken ct = default)
        => inner.DeleteUnitAsync(organizationId, actorId, unitId, nowUtc, ct);
}
