// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Exceptions;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Codec.Pooling;
using NSubstitute;
using Nx.Abstractions.Persistence.Push;
using BootstrapOrganizationCommand = Nx.Abstractions.Identity.Organizations.BootstrapOrganizationCommand;
using Nx.Application.Identity.DataSubjects;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Application.Push;
using Nalix.SDK.Options;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Session;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Host.Tests.Realtime;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Sessions;

/// <summary>What a connection with a temporary password may send and receive, over the real dispatch pipeline.</summary>
[Collection("NxHostWebSocket")]
public sealed class TemporaryPasswordWebSocketIntegrationTests : IAsyncLifetime
{
    private const string Slug = "temp-organization";
    private const string OwnerEmail = "owner@temp.vn";
    private const string OwnerPassword = "Owner-Password-123!";
    private const string TemporaryPassword = "Temp-Password-123!";
    private const string NewPassword = "Chosen-Password-456!";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private readonly InMemoryPushDeviceRegistry _devices = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly List<SocketSession> _sessions = [];
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57330/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public TemporaryPasswordWebSocketIntegrationTests() => _chatStore = new InMemoryChatStore(_time, _store);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-temp-password-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        TestPbkdf2Config.EnsureFastIterations();
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = Slug,
            OrganizationName = "Temporary Organization",
            OwnerEmail = OwnerEmail,
            OwnerDisplayName = "Owner",
            OwnerPassword = OwnerPassword,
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
                IdentityServices identity = new()
                {
                    Sessions = new IdentitySessionService(
                        _store, _store, _store, authThrottle, permissionResolver, realtime.Publisher, _time,
                        NullLogger<IdentitySessionService>.Instance, _devices, _store),
                    Members = new MemberAccountService(_store, _store, _store, _store, realtime.Publisher, _time, new InMemoryStorageObjectStore(), FailingPushInvalidation(), _store),
                    Rbac = new OrganizationRbacService(_store, _store, permissionResolver, realtime.Publisher, _time),
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };

                return new HostServices
                {
                    Identity = identity,
                    Chat = ChatComposition.CreateChatServices(
                        new ChatStores
                        {
                            Rooms = _chatStore,
                            Timeline = _chatStore,
                            Labels = _chatStore,
                            Moderation = _chatStore,
                            Preferences = _chatStore,
                            Pins = _chatStore,
                            Mutations = _chatStore,
                            Reactions = _chatStore,
                            Administration = _chatStore,
                            Search = _chatStore,
                            Board = _chatStore,
                            DirectMessagePolicy = _chatStore,
                            SendPrecheck = new InMemorySendPrecheckStore(_chatStore, _chatStore, _store),
                            Friendships = _chatStore,
                            Invitations = _chatStore,
                            Oversee = _chatStore,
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
                        _devices,
                        new InMemoryDataSubjectStore(), _store),
                    PrivacyNotices = new PrivacyNoticeService(_store, _time),
                    PushDevices = new PushDeviceService(_devices),
                };
            })).ConfigureAwait(false);

        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
    }

    public async Task DisposeAsync()
    {
        foreach (SocketSession session in _sessions)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }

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
    public async Task FlaggedMember_IsRefusedEverythingElse_AfterSignInAndAfterResume()
    {
        SocketSession owner = await this.SignInOwnerAsync().ConfigureAwait(true);
        _ = await ProvisionAsync(owner, "temp@temp.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        // The same member on a second device: the session a flagged connection must not be able to revoke.
        SocketSession other = await this.ConnectAsync().ConfigureAwait(true);
        Guid otherDevice = Guid.NewGuid();
        SignInWithPasswordOutcome otherSignIn = await SignInAsync(other, "temp@temp.vn", TemporaryPassword, otherDevice).ConfigureAwait(true);

        SocketSession first = await this.ConnectAsync().ConfigureAwait(true);
        Guid device = Guid.NewGuid();
        SignInWithPasswordOutcome signIn = await SignInAsync(first, "temp@temp.vn", TemporaryPassword, device).ConfigureAwait(true);
        Assert.True(signIn.MustChangePassword);
        await AssertHeldAsync(first, signIn.MemberId, otherSignIn.DeviceSessionId).ConfigureAwait(true);

        SocketSession resumed = await this.ConnectAsync().ConfigureAwait(true);
        SessionAuthOutcome resume = await resumed.DeviceSessions
            .AuthenticateSessionAsync(signIn.SessionToken, device).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, resume.Status);
        Assert.True(resume.MustChangePassword);
        await AssertHeldAsync(resumed, signIn.MemberId, otherSignIn.DeviceSessionId).ConfigureAwait(true);

        // Both end the caller's own session, so the server may disconnect before the reply: the token tells.
        await EndingOwnSessionAsync(resumed.DeviceSessions.RevokeDeviceSessionAsync(Guid.Empty, signIn.DeviceSessionId)).ConfigureAwait(true);
        await EndingOwnSessionAsync(other.DeviceSessions.SignOutSessionAsync()).ConfigureAwait(true);

        await this.AssertEndedAsync(signIn.SessionToken, device).ConfigureAwait(true);
        await this.AssertEndedAsync(otherSignIn.SessionToken, otherDevice).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangePassword_LiftsTheGate_OnTheSameConnection(bool customRoleWithoutChangePermission)
    {
        SocketSession owner = await this.SignInOwnerAsync().ConfigureAwait(true);
        string role = SystemRoleCatalog.MemberSlug;
        if (customRoleWithoutChangePermission)
        {
            role = "reader";
            (OpStatus roleStatus, _) = await owner.Roles.UpsertOrganizationRoleAsync(
                role, "Reader", 50, [Permissions.SessionManageOwn, Permissions.OrganizationMemberRead]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, roleStatus);
        }

        Guid memberId = await ProvisionAsync(owner, "temp@temp.vn", role).ConfigureAwait(true);
        SocketSession member = await this.ConnectAsync().ConfigureAwait(true);
        _ = await SignInAsync(member, "temp@temp.vn", TemporaryPassword).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<RequestRejectedException>(() => member.Compliance.GetPrivacyNoticeStatusAsync()).ConfigureAwait(true);

        // In a room before the change, so only the change can put this connection in the room's group.
        OpenRoomOutcome channel = await owner.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "held").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await owner.Rooms.AddRoomMembersAsync(channel.RoomId, [memberId]).ConfigureAwait(true));

        TaskCompletionSource roomPushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable timeline = member.Messages.SubscribeRoomTimeline(_ => roomPushed.TrySetResult());

        PasswordWriteSnapshot changed = await member.DeviceSessions
            .ChangeOwnPasswordAsync(TemporaryPassword, NewPassword).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, changed.Status);

        Assert.NotNull(await member.Compliance.GetPrivacyNoticeStatusAsync().ConfigureAwait(true));
        TaskCompletionSource<string[]> pushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = member.Roles.SubscribeMemberPermissionsChanged(nodes =>
        {
            if (nodes.Contains(Permissions.ComplianceAuditRead))
            {
                _ = pushed.TrySetResult(nodes);
            }
        });
        await SetRolesAsync(owner, memberId, role, SystemRoleCatalog.AuditorSlug).ConfigureAwait(true);
        Assert.NotEmpty(await pushed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true));

        SendMessageOutcome sent = await owner.Messages.SendMessageAsync(channel.RoomId, Guid.NewGuid(), "hello").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, sent.Status);
        await roomPushed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
    }

    [Fact]
    public async Task FlaggedConnection_GetsNoRoomOrPermissionPush_AndIsStillDisconnectedWhenDisabled()
    {
        SocketSession owner = await this.SignInOwnerAsync().ConfigureAwait(true);
        Guid memberId = await ProvisionAsync(owner, "temp@temp.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);

        SocketSession member = await this.ConnectAsync().ConfigureAwait(true);
        _ = await SignInAsync(member, "temp@temp.vn", TemporaryPassword).ConfigureAwait(true);

        int roomPushes = 0;
        int permissionPushes = 0;
        using IDisposable timeline = member.Messages.SubscribeRoomTimeline(_ => Interlocked.Increment(ref roomPushes));
        using IDisposable rooms = member.Rooms.SubscribeRoomListChanged(_ => Interlocked.Increment(ref roomPushes));
        using IDisposable permissions = member.Roles.SubscribeMemberPermissionsChanged(_ => Interlocked.Increment(ref permissionPushes));
        TaskCompletionSource<SessionRevokeReason> revoked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable revocation = member.DeviceSessions.SubscribeSessionRevoked(reason => _ = revoked.TrySetResult(reason));

        // Added to a room while connected, then a message in it and a change of the member's roles.
        OpenRoomOutcome channel = await owner.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "held").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, channel.Status);
        Assert.Equal(OpStatus.Ok, await owner.Rooms.AddRoomMembersAsync(channel.RoomId, [memberId]).ConfigureAwait(true));
        SendMessageOutcome sent = await owner.Messages.SendMessageAsync(channel.RoomId, Guid.NewGuid(), "hello").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, sent.Status);
        await SetRolesAsync(owner, memberId, SystemRoleCatalog.MemberSlug, SystemRoleCatalog.AuditorSlug).ConfigureAwait(true);

        using PacketScope<SetMemberDisabled> disable = PacketFactory<SetMemberDisabled>.Acquire();
        disable.Value.TargetMemberId = memberId;
        disable.Value.Disabled = true;
        using MutationResult result = await owner.RequestAsync<MutationResult>(disable.Value).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, result.Status);

        // The revocation is sent after the earlier pushes, so whatever was meant for this connection has arrived.
        Assert.Equal(SessionRevokeReason.AccountDisabled, await revoked.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true));
        Assert.Equal(0, Volatile.Read(ref roomPushes));
        Assert.Equal(0, Volatile.Read(ref permissionPushes));
    }

    [Fact]
    public async Task AFailureAfterTheChangeIsWritten_StillReleasesTheConnection()
    {
        SocketSession owner = await this.SignInOwnerAsync().ConfigureAwait(true);
        _ = await ProvisionAsync(owner, "temp@temp.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        SocketSession other = await this.ConnectAsync().ConfigureAwait(true);
        _ = await SignInAsync(other, "temp@temp.vn", TemporaryPassword).ConfigureAwait(true);
        SocketSession member = await this.ConnectAsync().ConfigureAwait(true);
        _ = await SignInAsync(member, "temp@temp.vn", TemporaryPassword).ConfigureAwait(true);

        // Revoking the other session is what reaches the push registry, which fails here.
        PasswordWriteSnapshot changed = await member.DeviceSessions
            .ChangeOwnPasswordAsync(TemporaryPassword, NewPassword, revokeOtherSessions: true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, changed.Status);
        Assert.NotNull(await member.Compliance.GetPrivacyNoticeStatusAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task ARoleGivenWhileTheMemberWasHeld_IsSentWithTheRelease()
    {
        SocketSession owner = await this.SignInOwnerAsync().ConfigureAwait(true);
        Guid memberId = await ProvisionAsync(owner, "temp@temp.vn", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        SocketSession member = await this.ConnectAsync().ConfigureAwait(true);
        _ = await SignInAsync(member, "temp@temp.vn", TemporaryPassword).ConfigureAwait(true);
        TaskCompletionSource<string[]> pushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable sub = member.Roles.SubscribeMemberPermissionsChanged(nodes => _ = pushed.TrySetResult(nodes));

        await SetRolesAsync(owner, memberId, SystemRoleCatalog.MemberSlug, SystemRoleCatalog.AuditorSlug).ConfigureAwait(true);
        PasswordWriteSnapshot changed = await member.DeviceSessions
            .ChangeOwnPasswordAsync(TemporaryPassword, NewPassword).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, changed.Status);
        string[] applied = await pushed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
        Assert.Contains(Permissions.ComplianceAuditRead, applied);
    }

    [Fact]
    public void FlaggedConnection_IsNotAnOnlineAgent()
    {
        RealtimeTestKit kit = new();
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = kit.Connect(organization, member);
        ConnectionRegistryAgentPresence presence = new(kit.Registry);
        Assert.True(presence.IsOnline(organization, member));

        Assert.True(kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));
        kit.Registry.BindPrincipal(connection.Connection, principal! with { MustChangePassword = true });

        Assert.False(presence.IsOnline(organization, member));
    }

    [Fact]
    public async Task DisconnectingTheMember_ReachesAFlaggedConnectionToo()
    {
        RealtimeTestKit kit = new();
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection connection = kit.Connect(organization, member);
        Assert.True(kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));
        kit.Registry.BindPrincipal(connection.Connection, principal! with { MustChangePassword = true });

        await kit.Publisher.DisconnectMemberAsync(organization, member, SessionRevokeReason.AccountDisabled).ConfigureAwait(true);

        _ = Assert.Single(connection.Disconnects);
    }

    private static async Task AssertHeldAsync(SocketSession session, Guid memberId, Guid otherDeviceSessionId)
    {
        RequestRejectedException read = await Assert.ThrowsAsync<RequestRejectedException>(() => session.Rooms.SyncRoomsAsync()).ConfigureAwait(true);
        Assert.Equal(ProtocolReason.UNAUTHORIZED, read.Reason);
        RequestRejectedException notice = await Assert.ThrowsAsync<RequestRejectedException>(() => session.Compliance.GetPrivacyNoticeStatusAsync()).ConfigureAwait(true);
        Assert.Equal(ProtocolReason.UNAUTHORIZED, notice.Reason);
        RequestRejectedException push = await Assert.ThrowsAsync<RequestRejectedException>(() => session.PushDevices
            .RegisterPushDeviceAsync(PushDeviceProvider.Fcm, PushDevicePlatform.Android, "fcm-token-1", "com.nx.chat", "vi-VN")).ConfigureAwait(true);
        Assert.Equal(ProtocolReason.UNAUTHORIZED, push.Reason);
        Assert.Equal(OpStatus.Forbidden, await session.DeviceSessions
            .RevokeDeviceSessionAsync(memberId, otherDeviceSessionId).ConfigureAwait(true));
    }

    private static IPushDeviceRegistry FailingPushInvalidation()
    {
        IPushDeviceRegistry registry = Substitute.For<IPushDeviceRegistry>();
        _ = registry.InvalidateDevicesForSessionsAsync(default, default!, default)
            .ReturnsForAnyArgs(Task.FromException<int>(new IOException("push registry")));
        return registry;
    }

    private static async Task EndingOwnSessionAsync(Task<OpStatus> request)
    {
        try
        {
            Assert.Equal(OpStatus.Ok, await request.ConfigureAwait(true));
        }
        catch (NetworkException)
        {
            // Disconnected before the reply.
        }
    }

    private async Task AssertEndedAsync(string sessionToken, Guid deviceId)
    {
        SocketSession session = await this.ConnectAsync().ConfigureAwait(true);
        SessionAuthOutcome outcome = await session.DeviceSessions.AuthenticateSessionAsync(sessionToken, deviceId).ConfigureAwait(true);
        Assert.NotEqual(OpStatus.Ok, outcome.Status);
    }

    private static async Task<Guid> ProvisionAsync(SocketSession owner, string email, string roleSlug)
    {
        (OpStatus status, Guid memberId, _) = await owner.Members
            .ProvisionMemberAsync(email, "Temp", TemporaryPassword, mustChangePassword: true, roleGrants: [RoleGrantWire.Permanent(roleSlug)])
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, status);
        return memberId;
    }

    private static async Task SetRolesAsync(SocketSession owner, Guid memberId, string current, string added)
        => Assert.Equal(OpStatus.Ok, await owner.Roles.SetMemberRolesAsync(
            memberId,
            [RoleGrantWire.Permanent(current), RoleGrantWire.Permanent(added)],
            [RoleGrantWire.Permanent(current)]).ConfigureAwait(true));

    private static async Task<SignInWithPasswordOutcome> SignInAsync(SocketSession session, string email, string password, Guid? deviceId = null)
    {
        SignInWithPasswordOutcome outcome = await session.DeviceSessions
            .SignInWithPasswordAsync(Slug, email, password, deviceId ?? Guid.NewGuid(), "Phone").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        return outcome;
    }

    private async Task<SocketSession> SignInOwnerAsync()
    {
        SocketSession owner = await this.ConnectAsync().ConfigureAwait(true);
        _ = await SignInAsync(owner, OwnerEmail, OwnerPassword).ConfigureAwait(true);
        return owner;
    }

    private async Task<SocketSession> ConnectAsync()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-temporary-password",
        });
        _sessions.Add(session);
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
        return session;
    }
}
