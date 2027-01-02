// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using NSubstitute;
using Nx.Abstractions.Realtime;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Application.Identity;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Organizations;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Identity;

[Collection("NxHostWebSocket")]
public sealed class OrganizationSettingsWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly InMemoryStorageObjectStore _storageStore = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57330/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _organizationA;
    private OrganizationId _organizationB;
    private MemberId _aliceId;
    private MemberId _bobId;
    private MemberId _auditorId;
    private MemberId _adminId;
    private MemberId _carolId;
    private MemberId _ownerId;

    public OrganizationSettingsWebSocketIntegrationTests() => _chatStore = new InMemoryChatStore(_time, _identityStore);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-orgsettings-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        _organizationA = OrganizationId.NewVersion7();
        _organizationB = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();
        _auditorId = MemberId.NewVersion7();
        _adminId = MemberId.NewVersion7();
        _carolId = MemberId.NewVersion7();
        _ownerId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organizationA,
            Slug = "chat-a",
            Name = "Chat Organization A",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organizationB,
            Slug = "chat-b",
            Name = "Chat Organization B",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _identityStore.EnsureSystemRolesSeededAsync(_organizationA, SystemRoleCatalog.CreateSystemRoles(_organizationA, now)).ConfigureAwait(false);
        await _identityStore.EnsureSystemRolesSeededAsync(_organizationB, SystemRoleCatalog.CreateSystemRoles(_organizationB, now)).ConfigureAwait(false);

        await this.SeedMemberAsync(_organizationA, _aliceId, "alice@chata.vn", "Alice", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _bobId, "bob@chata.vn", "Bob", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _auditorId, "auditor@chata.vn", "Auditor", OrganizationRole.Member, SystemRoleCatalog.AuditorSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationB, _carolId, "carol@chatb.vn", "Carol", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _adminId, "admin@chata.vn", "Admin", OrganizationRole.Admin, SystemRoleCatalog.AdminSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _ownerId, "owner@chata.vn", "Owner", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, now).ConfigureAwait(false);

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
                TestPbkdf2Config.EnsureFastIterations();
                MemberPermissionResolver permissionResolver = new(_identityStore, _identityStore, _identityStore, realtime.Publisher, _time);
                MemberAccountService members = new(_identityStore, _identityStore, _identityStore, _identityStore, realtime.Publisher, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _identityStore);
                OrganizationRbacService rbac = new(_identityStore, _identityStore, permissionResolver, realtime.Publisher, _time);
                IdentitySessionService service = new(
                    _identityStore,
                    _identityStore,
                    _identityStore,
                    authThrottle,
                    permissionResolver,
                    realtime.Publisher,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    _identityStore);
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
                    OrganizationSettings = new OrganizationSettingsService(_identityStore, realtime.Organization, _time, _identityStore, Substitute.For<IOpenSessionConnections>()),
                    AuditLog = new AuditLogService(_identityStore),
                    Chat = ChatComposition.CreateChatServices(
                        new ChatStores
                        {
                            Rooms = _chatStore,
                            Timeline = _chatStore,
                            Labels = _chatStore,
                            Moderation = _chatStore,
                            Preferences = _chatStore,
                            Pins = _chatStore,
                            Search = _chatStore,
                            Board = _chatStore,
                            DirectMessagePolicy = _chatStore,
                            SendPrecheck = new InMemorySendPrecheckStore(_chatStore, _chatStore, _identityStore),
                            Friendships = _chatStore,
                            Invitations = _chatStore,
                            Oversee = _chatStore,
                            Mutations = _chatStore,
                            Reactions = _chatStore,
                            Administration = _chatStore,
                        },
                        _identityStore,
                        realtime.Publisher,
                        _time,
                        NullLogger.Instance,
                        new InMemoryStorageObjectStore(),
                        realtime.Presence),
                    Storage = new Nx.Application.Storage.StorageService(
                        _storageStore,
                        _chatStore,
                        _chatStore,
                        _identityStore,
                        new Nx.Infrastructure.Storage.HmacKeccakStorageTicketSigner("ws-test-storage-secret-2026"),
                        _time,
                        "http://127.0.0.1:8080",
                        new Nx.Application.Storage.MediaAccess(new InMemoryOmnichannelStore(), new InMemoryRoutingStore(new InMemoryOmnichannelStore(), _time)),
                        null, new Nx.Application.Storage.StorageQuota(new Nx.Server.TestDoubles.Storage.InMemoryStorageUsageStore(), TimeProvider.System, null)),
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
    public async Task SetThenGet_OverWebSocket_ReturnsOkAndTheNewValue()
    {
        SocketSession admin = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(admin, "admin", "admin@chata.vn", "Admin", "chat-a").ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, true), await admin.Settings.GetOrganizationChatSettingsAsync().ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await admin.Settings.SetChatReceiptsEnabledAsync(false).ConfigureAwait(true));
            Assert.Equal((OpStatus.Ok, false), await admin.Settings.GetOrganizationChatSettingsAsync().ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await admin.Settings.SetChatReceiptsEnabledAsync(true).ConfigureAwait(true));
            Assert.Equal((OpStatus.Ok, true), await admin.Settings.GetOrganizationChatSettingsAsync().ConfigureAwait(true));
        }
        finally
        {
            await admin.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetChatReceiptsEnabled_UnauthenticatedSession_IsRejected()
    {
        SocketSession anonymous = this.CreateClient();
        try
        {
            Assert.True((await anonymous.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            OpStatus status = await StatusOfAsync(() => anonymous.Settings.SetChatReceiptsEnabledAsync(false)).ConfigureAwait(true);

            Assert.NotEqual(OpStatus.Ok, status);
            Assert.True((await _identityStore.GetOrganizationAsync(_organizationA).ConfigureAwait(true))!.ChatReceiptsEnabled);
        }
        finally
        {
            await anonymous.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task BothPackets_WithoutSettingsManage_AreForbidden_AndWriteNoAudit()
    {
        SocketSession alice = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);

            OpStatus set = await StatusOfAsync(() => alice.Settings.SetChatReceiptsEnabledAsync(false)).ConfigureAwait(true);
            OpStatus get = await StatusOfAsync(async () => (await alice.Settings.GetOrganizationChatSettingsAsync().ConfigureAwait(true)).Status).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, set);
            Assert.Equal(OpStatus.Forbidden, get);
            Assert.True((await _identityStore.GetOrganizationAsync(_organizationA).ConfigureAwait(true))!.ChatReceiptsEnabled);
            Assert.DoesNotContain(
                _identityStore.AuditEntriesSnapshot(),
                a => a.Action is AuditAction.ChatReceiptsEnabled or AuditAction.ChatReceiptsDisabled);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SignInRules_OverWebSocket_AreReadAndSaved_AndAnOlderViewIsStale()
    {
        SocketSession admin = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(admin, "admin", "admin@chata.vn", "Admin", "chat-a").ConfigureAwait(true);
            SignInRulesSnapshot stricter = new(12, 14, 60, 3);

            (OpStatus read, SignInRulesSnapshot before, int version) = await admin.Settings.GetSignInRulesAsync().ConfigureAwait(true);
            OpStatus saved = await admin.Settings.SetSignInRulesAsync(stricter, version).ConfigureAwait(true);
            OpStatus again = await StatusOfAsync(() => admin.Settings.SetSignInRulesAsync(new SignInRulesSnapshot(8, 30, 90, 0), version)).ConfigureAwait(true);
            (_, SignInRulesSnapshot after, int newVersion) = await admin.Settings.GetSignInRulesAsync().ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, new SignInRulesSnapshot(8, 30, 90, 0)), (read, before));
            Assert.Equal((OpStatus.Ok, OpStatus.Stale), (saved, again));
            Assert.Equal((stricter, version + 1), (after, newVersion));
        }
        finally
        {
            await admin.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SignInRules_WithoutSettingsManage_AreForbidden_AndUnchanged()
    {
        SocketSession alice = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);

            (OpStatus read, SignInRulesSnapshot rules, _) = await alice.Settings.GetSignInRulesAsync().ConfigureAwait(true);
            OpStatus set = await StatusOfAsync(() => alice.Settings.SetSignInRulesAsync(new SignInRulesSnapshot(12, 30, 90, 0), 0)).ConfigureAwait(true);

            Assert.Equal((OpStatus.Forbidden, default(SignInRulesSnapshot)), (read, rules));
            Assert.Equal(OpStatus.Forbidden, set);
            Assert.Equal(SignInRules.Default, (await _identityStore.GetOrganizationAsync(_organizationA).ConfigureAwait(true))!.SignInRules);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public void SystemRoles_OwnerAndAdminHoldSettingsManage_OthersDoNot()
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(_organizationA, _time.GetUtcNow());
        Assert.Equal(8, roles.Count);

        foreach (OrganizationRoleDefinition role in roles)
        {
            bool holds = EffectivePermissionSet.FromDefinitions([role]).HasPermission(Permissions.OrganizationSettingsManage);
            bool expected = role.Slug is SystemRoleCatalog.OwnerSlug or SystemRoleCatalog.AdminSlug;
            Assert.True(expected == holds, $"Role '{role.Slug}' settings.manage expected {expected} but was {holds}.");
        }
    }

    [Fact]
    public async Task SetChatReceiptsEnabledFalse_ThenTyping_PublishesNoTypingEvent_AndGetRoomReadStatesReportsReceiptsDisabled()
    {
        SocketSession admin = this.CreateClient();
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(admin, "admin", "admin@chata.vn", "Admin", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            ConcurrentQueue<RoomTypingPush> bobTyping = new();
            using IDisposable bobSub = bob.Messages.SubscribeRoomTyping(bobTyping.Enqueue);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "switch", "t", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);
            SendMessageOutcome sent = await alice.Messages.SendMessageAsync(room.RoomId, Guid.CreateVersion7(), "hello").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, await bob.Messages.MarkRoomReadAsync(room.RoomId, sent.RoomSeq).ConfigureAwait(true));

            Assert.Equal(OpStatus.Ok, await admin.Settings.SetChatReceiptsEnabledAsync(false).ConfigureAwait(true));
            _ = await alice.Messages.SetTypingAsync(room.RoomId, true).ConfigureAwait(true);
            await SocketFence.PassAsync(bob).ConfigureAwait(true);
            RoomReadStatesOutcome off = await alice.Messages.GetRoomReadStatesAsync(room.RoomId).ConfigureAwait(true);

            Assert.Empty(bobTyping);
            Assert.Equal(OpStatus.Ok, off.Status);
            Assert.False(off.ReceiptsEnabled);
            Assert.Empty(off.MemberIds);
            Assert.Empty(off.ReadSeqs);

            Assert.Equal(OpStatus.Ok, await admin.Settings.SetChatReceiptsEnabledAsync(true).ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await alice.Messages.SetTypingAsync(room.RoomId, true).ConfigureAwait(true));
            await SocketFence.PassAsync(bob).ConfigureAwait(true);
            RoomReadStatesOutcome on = await alice.Messages.GetRoomReadStatesAsync(room.RoomId).ConfigureAwait(true);

            _ = Assert.Single(bobTyping);
            Assert.True(on.ReceiptsEnabled);
            Assert.Equal([_bobId.Value], on.MemberIds);
        }
        finally
        {
            await admin.DisposeAsync().ConfigureAwait(true);
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AuditLog_ListsTheChange_WithActionAndActor()
    {
        SocketSession admin = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(admin, "admin", "admin@chata.vn", "Admin", "chat-a").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, await admin.Settings.SetChatReceiptsEnabledAsync(false).ConfigureAwait(true));

            (OpStatus status, IReadOnlyList<AuditEntrySnapshot> entries, _, _) = await admin
                .Compliance.ReadAuditLogAsync(new AuditLogFilter { Actions = [AuditAction.ChatReceiptsDisabled] })
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            AuditEntrySnapshot entry = Assert.Single(entries);
            Assert.Equal(_adminId.Value, entry.ActorMemberId);
            Assert.Equal(AuditAction.ChatReceiptsDisabled, entry.Action);
            Assert.Equal(AuditTargetKind.None, entry.TargetKind);
        }
        finally
        {
            await admin.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Rename_AndLogo_ArePushedToTheOrganizationOnly_AndCarriedBySignInAndResume()
    {
        SocketSession admin = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession carol = this.CreateClient();
        SocketSession later = this.CreateClient();
        SocketSession resumed = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(admin, "admin", "admin@chata.vn", "Admin", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(carol, "carol", "carol@chatb.vn", "Carol", "chat-b").ConfigureAwait(true);
            ConcurrentQueue<(string Name, Guid Logo)> bobSaw = new();
            ConcurrentQueue<(string Name, Guid Logo)> carolSaw = new();
            using IDisposable bobSub = bob.Settings.SubscribeOrganizationProfileChanged((name, logo) => bobSaw.Enqueue((name, logo)));
            using IDisposable carolSub = carol.Settings.SubscribeOrganizationProfileChanged((name, logo) => carolSaw.Enqueue((name, logo)));
            Guid logoObject = Guid.CreateVersion7();

            Assert.Equal(OpStatus.Ok, await admin.Settings.SetOrganizationNameAsync("  Trường Lê Lợi  ").ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await admin.Settings.SetOrganizationLogoAsync(logoObject).ConfigureAwait(true));
            await SocketFence.PassAsync(bob).ConfigureAwait(true);
            await SocketFence.PassAsync(carol).ConfigureAwait(true);

            Assert.Equal([("Trường Lê Lợi", Guid.Empty), ("Trường Lê Lợi", logoObject)], bobSaw);
            Assert.Empty(carolSaw);

            _ = await later.ConnectAndNegotiateAsync().ConfigureAwait(true);
            Guid device = Guid.NewGuid();
            SignInWithPasswordOutcome signedIn = await later.DeviceSessions
                .SignInWithPasswordAsync("chat-a", "alice@chata.vn", "Test-Password-123!", device, "TestDevice").ConfigureAwait(true);
            Assert.Equal("Trường Lê Lợi", signedIn.OrganizationName);
            Assert.Equal(logoObject, signedIn.OrganizationLogoObjectId);

            _ = await resumed.ConnectAndNegotiateAsync().ConfigureAwait(true);
            SessionAuthOutcome again = await resumed.DeviceSessions.AuthenticateSessionAsync(signedIn.SessionToken, device).ConfigureAwait(true);
            Assert.Equal("Trường Lê Lợi", again.OrganizationName);
            Assert.Equal(logoObject, again.OrganizationLogoObjectId);
        }
        finally
        {
            await admin.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await carol.DisposeAsync().ConfigureAwait(true);
            await later.DisposeAsync().ConfigureAwait(true);
            await resumed.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task RenameAndLogo_WithoutSettingsManage_AreForbidden()
    {
        SocketSession alice = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, await StatusOfAsync(() => alice.Settings.SetOrganizationNameAsync("Tên khác")).ConfigureAwait(true));
            Assert.Equal(OpStatus.Forbidden, await StatusOfAsync(() => alice.Settings.SetOrganizationLogoAsync(Guid.Empty)).ConfigureAwait(true));
            Assert.Equal("Chat Organization A", (await _identityStore.GetOrganizationAsync(_organizationA).ConfigureAwait(true))!.Name);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static async Task<OpStatus> StatusOfAsync(Func<Task<OpStatus>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return RequestRejectionMapper.ToStatus(ex);
        }
    }

    private async Task<string> SignInAsync(
        SocketSession session,
        string subject,
        string email,
        string displayName,
        string organizationSlug,
        Guid? deviceId = null)
    {
        _ = subject;
        _ = displayName;
        WireHelloOutcome hello = await session.ConnectAndNegotiateAsync().ConfigureAwait(false);
        Assert.True(hello.IsOk);

        SignInWithPasswordOutcome complete = await session.DeviceSessions.SignInWithPasswordAsync(
            organizationSlug,
            email,
            "Test-Password-123!",
            deviceId ?? Guid.NewGuid(),
            "TestDevice").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, complete.Status);
        return complete.SessionToken;
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-chat",
        });

    private async Task SeedMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string email,
        string displayName,
        OrganizationRole role,
        string roleSlug,
        DateTimeOffset now)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await _identityStore.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
        RoleId roleId = roles.First(r => string.Equals(r.Slug, roleSlug, StringComparison.Ordinal)).Id;
        string passwordHash = Pbkdf2.Encoded.Hash("Test-Password-123!");
        await _identityStore.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = passwordHash,
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organizationId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(false);
    }
}
