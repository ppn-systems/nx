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
using NSubstitute;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Identity;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>
/// Proves the dispatcher runs <c>IPacketValidatable.Validate</c> for client-to-server bounds before the handler and the service layer.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed class C2SBoundsWebSocketIntegrationTests : IAsyncLifetime
{
    private const string OrganizationSlug = "bounds-organization";
    private const string OwnerEmail = "owner@bounds.vn";
    private const string OwnerPassword = "Owner-Password-123!";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _store = new();
    private readonly IRoomMembershipService _membership = Substitute.For<IRoomMembershipService>();
    private readonly IRoomMessagingService _messaging = Substitute.For<IRoomMessagingService>();
    private readonly IOmnichannelService _omnichannel = Substitute.For<IOmnichannelService>();
    private readonly ConnectionAuthThrottle _authThrottle = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57371/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-c2sbounds-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        _ = this._membership.AddRoomMembersAsync(default!, default, default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = this._omnichannel.SetAssigneesAsync(default!, default, default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));

        TestPbkdf2Config.EnsureFastIterations();
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = OrganizationSlug,
            OrganizationName = "Bounds Organization",
            OwnerEmail = OwnerEmail,
            OwnerDisplayName = "Bounds Owner",
            OwnerPassword = OwnerPassword,
        }).ConfigureAwait(false);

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
                MemberAccountService members = new(_store, _store, _store, _store, realtime, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _store);
                OrganizationRbacService rbac = new(_store, _store, permissionResolver, realtime, _time);
                IdentitySessionService service = new(
                    _store,
                    _store,
                    _store,
                    _authThrottle,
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
                    OnConnectionRemoved = _authThrottle.ClearConnection,
                };
            },
            chatFactory: (_, _) => new ChatServices
            {
                RoomBinder = Substitute.For<IConnectionRoomBinder>(),
                RoomCreation = Substitute.For<IRoomCreationService>(),
                RoomMembership = this._membership,
                Messaging = this._messaging,
                Sync = Substitute.For<IRoomSyncService>(),
                Labels = Substitute.For<IConversationLabelService>(),
                Moderation = Substitute.For<IRoomModerationService>(),
                Preferences = Substitute.For<IRoomPreferenceService>(),
                Board = Substitute.For<IRoomBoardService>(),
                Contacts = Substitute.For<IContactRelationshipService>(),
                Oversee = Substitute.For<IRoomOverseeService>(),
                Presence = Substitute.For<IRoomPresenceService>(),
                MessageActions = Substitute.For<IRoomMessageActionService>(),
                Reactions = Substitute.For<IRoomReactionService>(),
                Administration = Substitute.For<IRoomAdministrationService>(),
                Polls = Substitute.For<IRoomPollService>(),
            },
            omnichannelFactory: _ => this._omnichannel);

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
    public async Task AddRoomMembers_201Ids_IsRejectedBeforeHandler_ServiceNeverCalled_ConnectionStillUsable()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner).ConfigureAwait(true);
            Guid roomId = Guid.NewGuid();

            Guid[] atMax = NewIds(AddRoomMembers.MaxMemberIds);
            Assert.Equal(OpStatus.Ok, await owner.Rooms.AddRoomMembersAsync(roomId, atMax).ConfigureAwait(true));
            _ = await this._membership.ReceivedWithAnyArgs(1).AddRoomMembersAsync(default!, default, default!, default).ConfigureAwait(true);

            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
            Exception? failure = await Record.ExceptionAsync(() => owner.Rooms.AddRoomMembersAsync(roomId, NewIds(AddRoomMembers.MaxMemberIds + 1), cts.Token)).ConfigureAwait(true);

            Assert.NotNull(failure);
            _ = await this._membership.ReceivedWithAnyArgs(1).AddRoomMembersAsync(default!, default, default!, default).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await owner.Rooms.AddRoomMembersAsync(roomId, NewIds(3)).ConfigureAwait(true));
            _ = await this._membership.ReceivedWithAnyArgs(2).AddRoomMembersAsync(default!, default, default!, default).ConfigureAwait(true);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendMessage_BodyOver8192Utf8Bytes_IsRejectedBeforeHandler()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner).ConfigureAwait(true);

            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
            Exception? failure = await Record.ExceptionAsync(
                () => owner.Messages.SendMessageAsync(Guid.NewGuid(), Guid.CreateVersion7(), new string('a', SendMessage.MaxBodyUtf8Bytes + 1), ct: cts.Token)).ConfigureAwait(true);

            Assert.NotNull(failure);
            _ = await this._messaging.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!, default).ConfigureAwait(true);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SignInWithPassword_PasswordOver256_IsRejected_WithoutReply_AndAuthThrottleUntouched()
    {
        SocketSession client = this.CreateClient();
        try
        {
            Assert.True((await client.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
            Exception? failure = await Record.ExceptionAsync(
                () => client.DeviceSessions.SignInWithPasswordAsync(OrganizationSlug, OwnerEmail, new string('p', SignInWithPassword.MaxPassword + 1), Guid.NewGuid(), "Desktop", cts.Token)).ConfigureAwait(true);

            Assert.NotNull(failure);
            Assert.Equal(0, _authThrottle.TrackedAccountCount);

            Nx.Socket.Identity.SignInWithPasswordOutcome signIn = await client
                .DeviceSessions.SignInWithPasswordAsync(OrganizationSlug, OwnerEmail, OwnerPassword, Guid.NewGuid(), "Desktop")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);
        }
        finally
        {
            await client.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetConversationAssignees_20Ids_PassesValidator()
    {
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner).ConfigureAwait(true);

            OpStatus status = await owner.Conversations.SetConversationAssigneesAsync(Guid.NewGuid(), NewIds(SetConversationAssignees.MaxAssigneeMemberIds)).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            _ = await this._omnichannel.ReceivedWithAnyArgs(1).SetAssigneesAsync(default!, default, default!, default).ConfigureAwait(true);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static Guid[] NewIds(int count)
    {
        Guid[] ids = new Guid[count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = Guid.NewGuid();
        }

        return ids;
    }

    private static async Task SignInAsync(SocketSession session)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        Nx.Socket.Identity.SignInWithPasswordOutcome signIn = await session
            .DeviceSessions.SignInWithPasswordAsync(OrganizationSlug, OwnerEmail, OwnerPassword, Guid.NewGuid(), "Desktop")
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, signIn.Status);
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-c2sbounds",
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
