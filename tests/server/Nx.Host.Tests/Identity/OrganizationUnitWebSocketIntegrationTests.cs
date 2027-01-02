// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.SDK.Options;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Units;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests.Identity;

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
        _chat = new InMemoryChatStore(_time, _store);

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
        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        (_runtime, _wsUri) = await TestHost.StartAsync(port => TestHost.Build(
            Options(port),
            NullLogger.Instance,
            realtime =>
            {
                MemberPermissionResolver permissionResolver = new(_store, _store, _store, realtime.Publisher, _time);
                MemberAccountService members = new(_store, _store, _store, _store, realtime.Publisher, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store);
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
                    new InMemoryPushDeviceRegistry(),
                    _store);
                IdentityServices identity = new()
                {
                    Sessions = service,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };

                _units = new CountingOrganizationUnitStore(new InMemoryOrganizationUnitStore(_chat, _store));
                return new HostServices
                {
                    Identity = identity,
                    OrganizationUnits = new OrganizationUnitService(_units, realtime.Publisher, realtime.Publisher, _time, NullLogger.Instance, _chat),
                    Chat = ChatComposition.CreateChatServices(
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
                            Administration = _chat,
                            Mutations = _chat,
                        },
                        _store,
                        realtime.Publisher,
                        _time,
                        NullLogger.Instance,
                        new InMemoryStorageObjectStore(),
                        realtime.Presence),
                    MemberAdmin = new MemberAdminService(
                        _store,
                        _store,
                        _store,
                        new MemberPermissionResolver(_store, _store, _store, realtime.Publisher, _time),
                        realtime.Publisher,
                        _time,
                        new InMemoryPushDeviceRegistry(),
                        new InMemoryDataSubjectStore(),
                        _store),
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
            (OpStatus provStatus, Guid aliceId, _) = await owner
                .Members.ProvisionMemberAsync("alice@unit.vn", "Alice", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, provStatus);
            await SignInAsync(alice, "alice@unit.vn", "Temp-Password-123!").ConfigureAwait(true);

            ConcurrentQueue<ChatRoomListPush> pushes = new();
            using System.IDisposable sub = alice.Rooms.SubscribeRoomListChanged(pushes.Enqueue);

            (OpStatus createStatus, Guid unitId, Guid roomId) = await owner
                .Units.UpsertOrganizationUnitAsync(Guid.Empty, OrganizationUnitKind.Class, "Lớp 10A").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, createStatus);
            Assert.NotEqual(Guid.Empty, roomId);

            (OpStatus setStatus, int added, int removed) = await owner
                .Units.ChangeOrganizationUnitMembersAsync(unitId, [aliceId], []).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, setStatus);
            Assert.Equal(1, added);
            Assert.Equal(0, removed);
            await SocketFence.PassAsync(alice).ConfigureAwait(true);
            Assert.True(HasPush(pushes, roomId, RoomListChangeKind.Joined));

            SyncRoomsOutcome synced = await alice.Rooms.SyncRoomsAsync().ConfigureAwait(true);
            Assert.Contains(synced.Rooms, r => r.RoomId == roomId && r.ManagedUnitKind == OrganizationUnitKind.Class);

            OpStatus leave = await alice.Rooms.LeaveRoomAsync(roomId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, leave);

            Assert.Equal(OpStatus.Ok, await owner.Units.DeleteOrganizationUnitAsync(unitId).ConfigureAwait(true));
            await SocketFence.PassAsync(alice).ConfigureAwait(true);
            Assert.True(HasPush(pushes, roomId, RoomListChangeKind.RoomDeleted));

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
    public async Task ChangeUnitMembers_TellsTheManagedRoomOnce_AndNothingWhenNobodyMoved()
    {
        SocketSession owner = this.CreateClient();
        SocketSession alice = this.CreateClient();
        SocketSession carol = this.CreateClient();
        SocketSession dave = this.CreateClient();
        SocketSession mallory = this.CreateClient();
        try
        {
            await SignInAsync(owner, "owner@unit.vn", "Owner-Password-123!").ConfigureAwait(true);
            _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
            {
                OrganizationSlug = "other-organization",
                OrganizationName = "Other Organization",
                OwnerEmail = "mallory@other.vn",
                OwnerDisplayName = "Mallory",
                OwnerPassword = "Owner-Password-123!",
            }).ConfigureAwait(true);
            Guid[] members = new Guid[4];
            string[] emails = ["alice@unit.vn", "bob@unit.vn", "carol@unit.vn", "dave@unit.vn"];
            for (int i = 0; i < emails.Length; i++)
            {
                (OpStatus status, members[i], _) = await owner.Members
                    .ProvisionMemberAsync(emails[i], "Member " + i, "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                    .ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, status);
            }

            await SignInAsync(alice, "alice@unit.vn", "Temp-Password-123!").ConfigureAwait(true);
            await SignInAsync(carol, "carol@unit.vn", "Temp-Password-123!").ConfigureAwait(true);
            await SignInAsync(dave, "dave@unit.vn", "Temp-Password-123!").ConfigureAwait(true);
            await SignInAsync(mallory, "mallory@other.vn", "Owner-Password-123!", "other-organization").ConfigureAwait(true);
            // Each of the two is in a room of their own, so their silence is about this room.
            Assert.True((await dave.Rooms.CreateChannelAsync(RoomKind.PublicChannel, "another-room").ConfigureAwait(true)).IsOk);
            Assert.True((await mallory.Rooms.CreateChannelAsync(RoomKind.PublicChannel, "foreign-room").ConfigureAwait(true)).IsOk);
            ConcurrentQueue<Guid> carols = new();
            ConcurrentQueue<Guid> others = new();
            using IDisposable carolSubscription = carol.Rooms.SubscribeRoomMembersChanged(carols.Enqueue);
            using IDisposable daveSubscription = dave.Rooms.SubscribeRoomMembersChanged(others.Enqueue);
            using IDisposable mallorySubscription = mallory.Rooms.SubscribeRoomMembersChanged(others.Enqueue);
            ConcurrentQueue<Guid> events = new();
            using IDisposable subscription = alice.Rooms.SubscribeRoomMembersChanged(events.Enqueue);
            (_, Guid unitId, Guid roomId) = await owner.Units.UpsertOrganizationUnitAsync(Guid.Empty, OrganizationUnitKind.Class, "Events").ConfigureAwait(true);
            Assert.Equal((OpStatus.Ok, 1, 0), await owner.Units.ChangeOrganizationUnitMembersAsync(unitId, [members[0]], []).ConfigureAwait(true));
            await SocketFence.PassAsync(alice).ConfigureAwait(true);
            events.Clear();

            // Two join in one command: one event.
            Assert.Equal((OpStatus.Ok, 2, 0), await owner.Units.ChangeOrganizationUnitMembersAsync(unitId, [members[1], members[2]], []).ConfigureAwait(true));
            await SocketFence.PassAsync(alice).ConfigureAwait(true);
            Assert.Equal([roomId], events);
            events.Clear();
            await SocketFence.PassAsync(carol).ConfigureAwait(true);
            carols.Clear();

            Assert.Equal((OpStatus.Ok, 0, 0), await owner.Units.ChangeOrganizationUnitMembersAsync(unitId, [members[1]], []).ConfigureAwait(true));
            await SocketFence.PassAsync(alice).ConfigureAwait(true);
            Assert.Empty(events);

            Assert.Equal((OpStatus.Ok, 0, 1), await owner.Units.ChangeOrganizationUnitMembersAsync(unitId, [], [members[2]]).ConfigureAwait(true));
            await SocketFence.PassAsync(alice).ConfigureAwait(true);
            Assert.Equal([roomId], events);
            await SocketFence.PassAsync(carol).ConfigureAwait(true);
            await SocketFence.PassAsync(dave).ConfigureAwait(true);
            await SocketFence.PassAsync(mallory).ConfigureAwait(true);
            Assert.Empty(carols);
            Assert.Empty(others);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await alice.DisposeAsync().ConfigureAwait(true);
            await carol.DisposeAsync().ConfigureAwait(true);
            await dave.DisposeAsync().ConfigureAwait(true);
            await mallory.DisposeAsync().ConfigureAwait(true);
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

            Guid[] tooMany = new Guid[SetOrganizationUnitMembers.MaxChangedMemberIds + 1];
            for (int i = 0; i < tooMany.Length; i++)
            {
                tooMany[i] = Guid.NewGuid();
            }

            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
            // The dispatcher answers a FAIL directive (MALFORMED_PACKET), never a SetOrganizationUnitMembersReply, so the request cannot complete normally.
            Exception? failure = await Record.ExceptionAsync(() => owner.Units.ChangeOrganizationUnitMembersAsync(unitId, tooMany, [], cts.Token)).ConfigureAwait(true);
            bool gotReply = failure is null;

            Assert.False(gotReply, "An oversized request must not produce a SetOrganizationUnitMembersReply.");
            Assert.Equal(0, _units.SetCalls);

            (OpStatus status, int added, int _) = await owner.Units.ChangeOrganizationUnitMembersAsync(unitId, [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()], []).ConfigureAwait(true);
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

            Guid[] atMax = new Guid[SetOrganizationUnitMembers.MaxChangedMemberIds];
            for (int i = 0; i < atMax.Length; i++)
            {
                atMax[i] = Guid.NewGuid();
            }

            (OpStatus status, _, _) = await owner.Units.ChangeOrganizationUnitMembersAsync(unitId, atMax, []).ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, status);
            Assert.Equal(1, _units.SetCalls);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    // Both commands on the wire: what they change, who is refused, and that another organization's ids reach nothing.
    [Fact]
    public async Task ChangeUnitMembersAndEditMember_ThroughTheSocket_RefuseAPlainMemberAndAnotherOrganization()
    {
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = "other-organization",
            OrganizationName = "Other Organization",
            OwnerEmail = "owner@other.vn",
            OwnerDisplayName = "Other Owner",
            OwnerPassword = "Owner-Password-123!",
        }).ConfigureAwait(true);
        SocketSession owner = this.CreateClient();
        SocketSession plain = this.CreateClient();
        SocketSession foreign = this.CreateClient();
        try
        {
            await SignInAsync(owner, "owner@unit.vn", "Owner-Password-123!").ConfigureAwait(true);
            (_, Guid bobId, _) = await owner.Members
                .ProvisionMemberAsync("bob@unit.vn", "Bob", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            (_, Guid carolId, _) = await owner.Members
                .ProvisionMemberAsync("carol@unit.vn", "Carol", "Temp-Password-123!", mustChangePassword: false, roleGrants: [RoleGrantWire.Permanent(SystemRoleCatalog.MemberSlug)])
                .ConfigureAwait(true);
            (_, Guid unitId, _) = await owner.Units.UpsertOrganizationUnitAsync(Guid.Empty, OrganizationUnitKind.Class, "Wire").ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, 2, 0), await owner.Units.ChangeOrganizationUnitMembersAsync(unitId, [bobId, carolId], []).ConfigureAwait(true));
            Assert.Equal((OpStatus.Ok, 0, 1), await owner.Units.ChangeOrganizationUnitMembersAsync(unitId, [bobId], [carolId]).ConfigureAwait(true));
            Assert.Equal((OpStatus.Invalid, 0, 0), await owner.Units.ChangeOrganizationUnitMembersAsync(unitId, [carolId], [carolId]).ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await owner.Members.UpdateMemberByAdminAsync(carolId, "Carol Renamed", string.Empty).ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await owner.Members.UpdateMemberByAdminAsync(carolId, string.Empty, "carol2@unit.vn").ConfigureAwait(true));
            Assert.Equal(OpStatus.Invalid, await owner.Members.UpdateMemberByAdminAsync(carolId, string.Empty, string.Empty).ConfigureAwait(true));

            await SignInAsync(plain, "bob@unit.vn", "Temp-Password-123!").ConfigureAwait(true);
            _ = await Assert.ThrowsAsync<RequestRejectedException>(async () =>
                await plain.Units.ChangeOrganizationUnitMembersAsync(unitId, [carolId], []).ConfigureAwait(true)).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, await plain.Members.UpdateMemberByAdminAsync(carolId, "Taken", string.Empty).ConfigureAwait(true));

            Assert.True((await foreign.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Assert.Equal(OpStatus.Ok, (await foreign.DeviceSessions.SignInWithPasswordAsync("other-organization", "owner@other.vn", "Owner-Password-123!", Guid.NewGuid(), "Desktop").ConfigureAwait(true)).Status);
            Assert.Equal((OpStatus.NotFound, 0, 0), await foreign.Units.ChangeOrganizationUnitMembersAsync(unitId, [], [bobId]).ConfigureAwait(true));
            Assert.Equal(OpStatus.NotFound, await foreign.Members.UpdateMemberByAdminAsync(carolId, "Taken", string.Empty).ConfigureAwait(true));

            // A default member reads picture ids; members without a picture, unknown ones and another organization's are absent.
            (OpStatus read, IReadOnlyDictionary<Guid, Guid> pictures) = await plain.Members.GetMemberPicturesAsync([bobId, carolId]).ConfigureAwait(true);
            Assert.Equal((OpStatus.Ok, 0), (read, pictures.Count));
            Assert.Equal(OpStatus.Invalid, (await plain.Members.GetMemberPicturesAsync([]).ConfigureAwait(true)).Status);
            _ = await Assert.ThrowsAnyAsync<Exception>(async () =>
                await plain.Members.GetMemberPicturesAsync([.. Enumerable.Range(0, 101).Select(static _ => Guid.CreateVersion7())]).ConfigureAwait(true)).ConfigureAwait(true);

            (_, Guid[] left) = await owner.Units.ListOrganizationUnitMembersAsync(unitId).ConfigureAwait(true);
            Assert.Equal([bobId], left);
            (_, Nx.Socket.Identity.Members.MemberProfileSnapshot? carol) = await owner.Members.GetMemberProfileAsync(carolId).ConfigureAwait(true);
            Assert.Equal(("Carol Renamed", "carol2@unit.vn"), (carol!.DisplayName, carol.Email));
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await plain.DisposeAsync().ConfigureAwait(true);
            await foreign.DisposeAsync().ConfigureAwait(true);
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

    private static async Task SignInAsync(SocketSession session, string email, string password, string organizationSlug = "unit-organization")
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await session
            .DeviceSessions.SignInWithPasswordAsync(organizationSlug, email, password, Guid.NewGuid(), "Desktop")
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
}

/// <summary>Delegating organization-unit store that counts <see cref="IOrganizationUnitStore.ChangeUnitMembersAsync"/> calls.</summary>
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

    public Task<OrganizationUnitMutationOutcome> ChangeUnitMembersAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, IReadOnlyList<MemberId> addMemberIds, IReadOnlyList<MemberId> removeMemberIds, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref this._setCalls);
        return inner.ChangeUnitMembersAsync(organizationId, actorId, unitId, addMemberIds, removeMemberIds, nowUtc, ct);
    }

    public Task<OrganizationUnitMutationOutcome> DeleteUnitAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, DateTimeOffset nowUtc, CancellationToken ct = default)
        => inner.DeleteUnitAsync(organizationId, actorId, unitId, nowUtc, ct);
}
