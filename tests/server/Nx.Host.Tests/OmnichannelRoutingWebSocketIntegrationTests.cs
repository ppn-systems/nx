// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Pooling;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Identity;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Routing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.C2S;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Nx.Server.TestDoubles;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Xunit;
using WireOmni = Nx.Contracts.Omnichannel;

namespace Nx.Host.Tests;

/// <summary>
/// End-to-end Nalix WebSocket tests for the omnichannel routing opcodes and the routing-aware realtime fan-out,
/// backed by the in-memory stores: allow/deny for all six request opcodes, automatic assignment of an inbound
/// conversation, and server-side visibility enforcement.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed class OmnichannelRoutingWebSocketIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryOmnichannelStore _omniStore = new();

    private static OmnichannelStores AllStores(InMemoryOmnichannelStore x)
        => new()
        {
            Registry = x,
            Accounts = x,
            Commands = x,
            InboundEvents = x,
            InboundMessages = x,
            Conversations = x,
            Messages = x,
            OutboundMessages = x,
            MessageActions = x,
            MessageStates = x,
            Media = x,
            Proxies = x,
            Markers = new InMemoryConversationMarkerStore(x, x),
            GroupParticipants = new InMemoryGroupParticipantStore(x),
        };
    private InMemoryRoutingStore? _routingStore;

    private static RoutingStores AllRoutingStores(InMemoryRoutingStore x)
        => new()
        {
            Settings = x,
            Availability = x,
            AutoAssign = x,
            Queue = x,
        };

    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private OmnichannelNotifiers? _notifiers;
    private Uri _wsUri = new("ws://127.0.0.1:57351/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _organization;
    private MemberId _owner;
    private MemberId _agent1;
    private MemberId _agent2;
    private MemberId _plain;
    private Guid _accountId;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-omni-routing-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        _organization = OrganizationId.NewVersion7();
        _owner = MemberId.NewVersion7();
        _agent1 = MemberId.NewVersion7();
        _agent2 = MemberId.NewVersion7();
        _plain = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        await this.SeedOrganizationAsync(_organization, "route-a", now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organization, _owner, "owner@route-a.vn", "Owner", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organization, _agent1, "agent1@route-a.vn", "Agent 1", OrganizationRole.Member, SystemRoleCatalog.OmniAgentSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organization, _agent2, "agent2@route-a.vn", "Agent 2", OrganizationRole.Member, SystemRoleCatalog.OmniAgentSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organization, _plain, "plain@route-a.vn", "Plain", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);

        _accountId = Guid.CreateVersion7();
        _omniStore.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = _organization,
            Id = _accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = _owner,
        });
        _routingStore = new InMemoryRoutingStore(_omniStore, _time);
        _omniStore.Routing = _routingStore;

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

        AudienceResolver audience = new(_omniStore, _routingStore);
        _runtime = Startup.BuildHost(
            options,
            NullLogger.Instance,
            realtime =>
            {
                TestPbkdf2Config.EnsureFastIterations();
                MemberPermissionResolver permissionResolver = new(_identityStore, _identityStore, _identityStore, realtime, _time);
                MemberAccountService members = new(_identityStore, _identityStore, _identityStore, _identityStore, realtime, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _identityStore);
                OrganizationRbacService rbac = new(_identityStore, _identityStore, permissionResolver, realtime, _time);
                IdentitySessionService service = new(
                    _identityStore,
                    _identityStore,
                    _identityStore,
                    authThrottle,
                    permissionResolver,
                    realtime,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    _identityStore);
                return new IdentityServices
                {
                    Sessions = service,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };
            },
            omnichannelFactory: notifiers => OmnichannelComposition.CreateOmnichannelService(
                AllStores(_omniStore),
                _identityStore,
                notifiers.Conversations,
                _time,
                NullLogger<OmnichannelService>.Instance,
                AllRoutingStores(_routingStore),
                null,
                new InMemoryOmnichannelStore()),
            omniRoutingFactory: (notifiers, presence) => OmnichannelComposition.CreateRoutingService(
                AllStores(_omniStore),
                AllRoutingStores(_routingStore),
                _identityStore,
                notifiers.Conversations,
                notifiers.Routing,
                presence,
                _time,
                NullLoggerFactory.Instance),
            omniAudienceResolver: audience,
            omniNotifiersCreated: created => _notifiers = created);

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
    public async Task EveryRoutingOpcode_MemberWithoutOmnichannelPermissions_IsForbidden()
    {
        SocketSession plain = this.CreateClient();
        try
        {
            await SignInAsync(plain, "route-a", "plain@route-a.vn").ConfigureAwait(true);

            await ExpectForbiddenAsync<GetRoutingSettings>(plain, OmnichannelOpCode.GetRoutingSettings, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
            await ExpectForbiddenAsync<ListAgentAvailability>(plain, OmnichannelOpCode.ListAgentAvailability, static _ => { }).ConfigureAwait(true);

            await ExpectForbiddenAsync<SetRoutingSettings>(plain, OmnichannelOpCode.SetRoutingSettings, p => p.Settings = new WireOmni.Routing.RoutingSettingsWire { ChannelAccountId = _accountId }).ConfigureAwait(true);
            await ExpectForbiddenAsync<SetAgentAvailability>(plain, OmnichannelOpCode.SetAgentAvailability, p => p.Availability = AgentAvailability.Away).ConfigureAwait(true);
            await ExpectForbiddenAsync<ResetRoutingCycle>(plain, OmnichannelOpCode.ResetRoutingCycle, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
        }
        finally
        {
            await plain.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AgentWithoutChannelManage_CannotChangeSettings_ButCanReadAvailabilityAndSetOwnStatus()
    {
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(agent, "route-a", "agent1@route-a.vn").ConfigureAwait(true);

            await ExpectForbiddenAsync<GetRoutingSettings>(agent, OmnichannelOpCode.GetRoutingSettings, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
            await ExpectForbiddenAsync<SetRoutingSettings>(agent, OmnichannelOpCode.SetRoutingSettings, p => p.Settings = new WireOmni.Routing.RoutingSettingsWire { ChannelAccountId = _accountId }).ConfigureAwait(true);
            await ExpectForbiddenAsync<ResetRoutingCycle>(agent, OmnichannelOpCode.ResetRoutingCycle, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);

            using ListAgentAvailabilityReply list = await CallAsync<ListAgentAvailability, ListAgentAvailabilityReply>(agent, static _ => { }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, list.Status);

            using MutationResult away = await CallAsync<SetAgentAvailability, MutationResult>(agent, p => p.Availability = AgentAvailability.Away).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, away.Status);
            Assert.Equal(AgentAvailability.Away, this.AgentAvailabilityOf(_agent1));

            // Locking is admin-only.
            using MutationResult locked = await CallAsync<SetAgentAvailability, MutationResult>(agent, p => p.Availability = AgentAvailability.Locked).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, locked.Status);
        }
        finally
        {
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Owner_SetsRoundRobin_InboundConversationIsAssignedAndOnlyTheAssigneeIsNotifiedUnderAssignedOnly()
    {
        SocketSession owner = this.CreateClient();
        SocketSession agent1 = this.CreateClient();
        SocketSession agent2 = this.CreateClient();
        try
        {
            await SignInAsync(owner, "route-a", "owner@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent1, "route-a", "agent1@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent2, "route-a", "agent2@route-a.vn").ConfigureAwait(true);

            WireOmni.Routing.RoutingSettingsWire settings = new()
            {
                ChannelAccountId = _accountId,
                Mode = RoutingMode.RoundRobin,
                Visibility = VisibilityMode.AssignedOnly,
                OnlinePolicy = OnlinePolicy.IgnoreOnline,
                OffHoursPolicy = OffHoursPolicy.AssignAnyway,
                KeepReturningCustomerAgent = true,
                Agents =
                [
                    new WireOmni.Routing.RoutingAgentWire { MemberId = _agent1.Value, Weight = 1, SortOrder = 0 },
                ],
            };
            using MutationResult saved = await CallAsync<SetRoutingSettings, MutationResult>(owner, p => p.Settings = settings).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, saved.Status);

            using GetRoutingSettingsReply read = await CallAsync<GetRoutingSettings, GetRoutingSettingsReply>(owner, p => p.ChannelAccountId = _accountId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, read.Status);
            Assert.Equal(RoutingMode.RoundRobin, read.Settings.Mode);
            Assert.Equal(VisibilityMode.AssignedOnly, read.Settings.Visibility);
            Assert.Equal(_agent1.Value, Assert.Single(read.Settings.Agents).MemberId);

            TaskCompletionSource<Guid[]> assignee1 = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ConversationChangedEvent> assignee2 = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ChannelMessageEvent> message2 = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable s1 = agent1.Subscribe<ConversationChangedEvent>(e =>
            {
                if (e.Conversation.AssigneeMemberIds.Length > 0)
                {
                    _ = assignee1.TrySetResult([.. e.Conversation.AssigneeMemberIds]);
                }
            });
            using IDisposable s2 = agent2.Subscribe<ConversationChangedEvent>(e => _ = assignee2.TrySetResult(new ConversationChangedEvent()));
            using IDisposable s3 = agent2.Subscribe<ChannelMessageEvent>(e => _ = message2.TrySetResult(new ChannelMessageEvent()));

            Guid conversationId = await this.IngestInboundAsync("thread-1", "m1", "Xin chào").ConfigureAwait(true);

            Guid[] assignees = await assignee1.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal([_agent1.Value], assignees);
            ConversationRecord? stored = await _omniStore.GetConversationAsync(_organization, conversationId).ConfigureAwait(true);
            Assert.Equal([_agent1.Value], stored!.AssigneeMemberIds);

            await SocketFence.PassAsync(agent2).ConfigureAwait(true);
            Assert.False(assignee2.Task.IsCompleted, "a non-assignee must not receive the conversation under AssignedOnly");
            Assert.False(message2.Task.IsCompleted, "a non-assignee must not receive the message under AssignedOnly");

            // The non-assignee cannot list or sync the conversation either.
            using SyncConversationsReply list2 = await CallAsync<SyncConversations, SyncConversationsReply>(agent2, p => p.Limit = 20).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, list2.Status);
            Assert.Empty(list2.Conversations);
            using SyncConversationReply sync2 = await CallAsync<SyncConversation, SyncConversationReply>(agent2, p =>
            {
                p.ConversationId = conversationId;
                p.Limit = 10;
            }).ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, sync2.Status);

            // The assignee sees it.
            using SyncConversationsReply list1 = await CallAsync<SyncConversations, SyncConversationsReply>(agent1, p => p.Limit = 20).ConfigureAwait(true);
            Assert.Equal(conversationId, Assert.Single(list1.Conversations).ConversationId);

            // The owner (holds the assign permission) always sees everything.
            using SyncConversationsReply listOwner = await CallAsync<SyncConversations, SyncConversationsReply>(owner, p => p.Limit = 20).ConfigureAwait(true);
            Assert.Equal(conversationId, Assert.Single(listOwner.Conversations).ConversationId);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent1.DisposeAsync().ConfigureAwait(true);
            await agent2.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AssignedAndUnassigned_HidesOthersConversationsButShowsTheUnassignedQueue()
    {
        SocketSession owner = this.CreateClient();
        SocketSession agent2 = this.CreateClient();
        try
        {
            await SignInAsync(owner, "route-a", "owner@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent2, "route-a", "agent2@route-a.vn").ConfigureAwait(true);

            WireOmni.Routing.RoutingSettingsWire settings = new()
            {
                ChannelAccountId = _accountId,
                Mode = RoutingMode.Manual,
                Visibility = VisibilityMode.AssignedAndUnassigned,
                OnlinePolicy = OnlinePolicy.IgnoreOnline,
                OffHoursPolicy = OffHoursPolicy.AssignAnyway,
            };
            using MutationResult saved = await CallAsync<SetRoutingSettings, MutationResult>(owner, p => p.Settings = settings).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, saved.Status);

            Guid unassigned = await this.IngestInboundAsync("thread-u", "mu", "chưa ai nhận").ConfigureAwait(true);
            Guid assigned = await this.IngestInboundAsync("thread-a", "ma", "đã giao").ConfigureAwait(true);
            _ = await _omniStore.SetConversationAssigneesAsync(_organization, assigned, [_agent1.Value], MemberId.NewVersion7()).ConfigureAwait(true);

            using SyncConversationsReply list = await CallAsync<SyncConversations, SyncConversationsReply>(agent2, p => p.Limit = 20).ConfigureAwait(true);
            Assert.Equal(unassigned, Assert.Single(list.Conversations).ConversationId);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent2.DisposeAsync().ConfigureAwait(true);
        }
    }

    private AgentAvailability AgentAvailabilityOf(MemberId member)
        => _routingStore!.GetAvailabilityAsync(_organization, member).GetAwaiter().GetResult();

    private async Task<Guid> IngestInboundAsync(string thread, string providerMessageId, string text)
    {
        string payload = JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, thread, providerMessageId, ClientMessageId: "c-" + providerMessageId, ContactName: "Khách Hàng", TimestampMs: 1_800_000_000_000, Text: text),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        Assert.True(await _omniStore.TryEnqueueInboundEventAsync(_organization, _accountId, "msg:" + providerMessageId, payload).ConfigureAwait(false));
        IRoutingService routing = OmnichannelComposition.CreateRoutingService(
            AllStores(_omniStore),
            AllRoutingStores(_routingStore!),
            _identityStore,
            _notifiers!.Conversations,
            _notifiers.Routing,
            new AlwaysOnlinePresence(),
            _time,
            NullLoggerFactory.Instance);
        using OmnichannelInboundWorker worker = new(
            _omniStore,
            _omniStore,
            _omniStore,
            _omniStore,
            _omniStore,
            _omniStore,
            new NoopListener(),
            _notifiers!.Conversations,
            _notifiers.Contacts,
            _time,
            TimeSpan.FromMinutes(30),
            NullLogger.Instance,
            routing, Substitute.For<IInboxQueryStore>());
        Assert.Equal(1, await worker.ProcessOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(false));

        IReadOnlyList<ConversationSummary> all = await _omniStore.ListConversationsForMemberAsync(_organization, _owner, 100).ConfigureAwait(false);
        foreach (ConversationSummary item in all)
        {
            if (string.Equals(item.Conversation.ProviderThreadId, thread, StringComparison.Ordinal))
            {
                return item.Conversation.Id;
            }
        }

        throw new InvalidOperationException("The inbound conversation was not created.");
    }

    private static async Task<TReply> CallAsync<TRequest, TReply>(SocketSession session, Action<TRequest> populate)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
    {
        using PacketScope<TRequest> lease = PacketFactory<TRequest>.Acquire();
        populate(lease.Value);
        return await session.RequestAsync<TReply>(lease.Value).ConfigureAwait(false);
    }

    private static async Task ExpectForbiddenAsync<TRequest>(SocketSession session, ushort opCode, Action<TRequest> populate)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
    {
        using MutationResult result = await CallAsync<TRequest, MutationResult>(session, populate).ConfigureAwait(false);
        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Equal(opCode, result.RequestOpCode);
    }

    private static async Task SignInAsync(SocketSession session, string organizationSlug, string email)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        SignInWithPasswordOutcome complete = await session.DeviceSessions.SignInWithPasswordAsync(
            organizationSlug,
            email,
            Password,
            Guid.NewGuid(),
            "OmniRoutingTestDevice").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, complete.Status);
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "omni-routing-e2e",
        });

    private async Task SeedOrganizationAsync(OrganizationId organization, string slug, DateTimeOffset now)
    {
        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = "Organization " + slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);
        await _identityStore.EnsureSystemRolesSeededAsync(organization, SystemRoleCatalog.CreateSystemRoles(organization, now)).ConfigureAwait(false);
    }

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
        RoleId roleId = default;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, roleSlug, StringComparison.Ordinal))
            {
                roleId = roles[i].Id;
                break;
            }
        }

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
                PasswordHash = Pbkdf2.Encoded.Hash(Password),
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

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class AlwaysOnlinePresence : IAgentPresence
    {
        public bool IsOnline(OrganizationId organizationId, MemberId memberId) => true;
    }

    private sealed class NoopListener : IPostgresNotificationListener
    {
        public Task RunAsync(
            IReadOnlyList<string> channels,
            Func<string, string, CancellationToken, Task> onNotification,
            Func<CancellationToken, Task> onCatchUp,
            CancellationToken ct)
            => Task.CompletedTask;
    }
}
