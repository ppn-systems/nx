// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nalix.SDK.Options;
using NSubstitute;
using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Chat.Contacts;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Omnichannel.Operations;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Chat.Administration.C2S;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Domain.Common;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests.Protocol;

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
    private readonly IRoomAdministrationService _administration = Substitute.For<IRoomAdministrationService>();
    private readonly IConversationAssignmentService _assignment = Substitute.For<IConversationAssignmentService>();
    private readonly ConnectionAuthThrottle _authThrottle = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57371/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-c2sbounds-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        _ = this._membership.AddRoomMembersAsync(default!, default, default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = this._assignment.SetAssigneesAsync(default!, default, default!, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));

        TestPbkdf2Config.EnsureFastIterations();
        _ = await new ServerBootstrapService(_store, _store, _store, _store, _time).BootstrapAsync(new BootstrapOrganizationCommand
        {
            OrganizationSlug = OrganizationSlug,
            OrganizationName = "Bounds Organization",
            OwnerEmail = OwnerEmail,
            OwnerDisplayName = "Bounds Owner",
            OwnerPassword = OwnerPassword,
        }).ConfigureAwait(false);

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
                    _authThrottle,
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
                    OnConnectionRemoved = _authThrottle.ClearConnection,
                };

                return new HostServices
                {
                    Identity = identity,
                    Chat = new ChatServices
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
                        Contacts = Substitute.For<IFriendshipService>(),
                        Oversee = Substitute.For<IRoomOverseeService>(),
                        Presence = Substitute.For<IRoomPresenceService>(),
                        MessageActions = Substitute.For<IRoomMessageActionService>(),
                        Reactions = Substitute.For<IRoomReactionService>(),
                        Administration = this._administration,
                        Polls = Substitute.For<IRoomPollService>(),
                    },
                    Omnichannel = new OmnichannelServices
                    {
                        Accounts = Substitute.For<IChannelAccountService>(),
                        AccountManager = Substitute.For<IChannelAccountManagerService>(),
                        TokenAccounts = Substitute.For<IAccessTokenAccountService>(),
                        Sync = Substitute.For<IConversationSyncService>(),
                        History = Substitute.For<IConversationHistoryService>(),
                        Assignment = this._assignment,
                        Markers = Substitute.For<IConversationMarkerService>(),
                        Outbound = Substitute.For<IOutboundMessageService>(),
                        MessageActions = Substitute.For<IChannelMessageActionService>(),
                        Operations = Substitute.For<IChannelOperationService>(),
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

            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await client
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
            _ = await this._assignment.ReceivedWithAnyArgs(1).SetAssigneesAsync(default!, default, default!, default).ConfigureAwait(true);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AdministeredMemberSearch_ReachesTheServiceWithTextAndCursor_AndItsAnswerComesBack()
    {
        Guid room = Guid.CreateVersion7();
        Guid after = Guid.CreateVersion7();
        Guid found = Guid.CreateVersion7();
        _ = this._administration.ListMembersAsync(default!, default, default!, default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult<(OpStatus, IReadOnlyList<RoomMemberSummaryRecord>, bool, PageTotal)>((
                OpStatus.Ok,
                [new RoomMemberSummaryRecord { MemberId = new MemberId(found), DisplayName = "Mai", Role = RoomMemberRole.Moderator, JoinedAt = _time.GetUtcNow() }],
                true,
                default)));
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner).ConfigureAwait(true);
            string atMax = new('a', ListAdministeredRoomMembers.MaxQuery);

            Nx.Socket.Chat.Administration.AdministeredRoomMembersOutcome page = await owner.RoomAdministration
                .ListMembersAsync(room, atMax, after, RoomMemberRole.Moderator, 25).ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, true), (page.Status, page.HasMore));
            Assert.Equal((found, "Mai", RoomMemberRole.Moderator), (page.Members[0].MemberId, page.Members[0].DisplayName, page.Members[0].Role));
            _ = await this._administration.Received(1)
                .ListMembersAsync(Arg.Any<RequestContext>(), new RoomId(room), atMax, new MemberId(after), RoomMemberRole.Moderator, 25, 0, Arg.Any<CancellationToken>())
                .ConfigureAwait(true);

            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
            Exception? failure = await Record.ExceptionAsync(
                () => owner.RoomAdministration.ListMembersAsync(room, atMax + "a", Guid.Empty, default, 25, cts.Token)).ConfigureAwait(true);

            Assert.NotNull(failure);
            _ = await this._administration.ReceivedWithAnyArgs(1).ListMembersAsync(default!, default, default!, default, default, default, default).ConfigureAwait(true);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AdministeredMemberSearch_WithoutTheRight_NeverReachesTheService()
    {
        const string email = "plain@bounds.vn";
        OrganizationRecord organization = (await _store.GetOrganizationBySlugAsync(OrganizationSlug).ConfigureAwait(true))!;
        RoleId memberRole = (await _store.ListOrganizationRolesAsync(organization.Id).ConfigureAwait(true))
            .First(static r => r.Slug == SystemRoleCatalog.MemberSlug).Id;
        await _store.CreateProvisionedMemberAsync(
            organization.Id,
            new MemberRecord
            {
                OrganizationId = organization.Id,
                Id = MemberId.NewVersion7(),
                DisplayName = "Plain Member",
                EmailNormalized = email,
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = Pbkdf2.Encoded.Hash(OwnerPassword),
                CreatedAt = _time.GetUtcNow(),
            },
            [new MemberRoleAssignment(memberRole, null)],
            new AuditLogEntry
            {
                OrganizationId = organization.Id,
                Id = Guid.CreateVersion7(),
                ActorMemberId = MemberId.Empty,
                TargetMemberId = MemberId.Empty,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(true);
        SocketSession client = this.CreateClient();
        try
        {
            Assert.True((await client.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await client
                .DeviceSessions.SignInWithPasswordAsync(OrganizationSlug, email, OwnerPassword, Guid.NewGuid(), "Desktop")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, signIn.Status);

            Exception? failure = await Record.ExceptionAsync(
                () => client.RoomAdministration.ListMembersAsync(Guid.CreateVersion7(), "mai", Guid.Empty, default, 25)).ConfigureAwait(true);

            _ = Assert.IsType<RequestRejectedException>(failure);
            _ = await this._administration.DidNotReceiveWithAnyArgs().ListMembersAsync(default!, default, default!, default, default, default, default).ConfigureAwait(true);
        }
        finally
        {
            await client.DisposeAsync().ConfigureAwait(true);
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
        Nx.Socket.Identity.Sessions.SignInWithPasswordOutcome signIn = await session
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
}
