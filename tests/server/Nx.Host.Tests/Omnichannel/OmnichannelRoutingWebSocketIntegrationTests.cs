// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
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
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Application.Omnichannel.Routing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing.C2S;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Handlers.Omnichannel;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Fixtures;
using Nx.Infrastructure.Omnichannel;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;
using WireOmni = Nx.Contracts.Omnichannel;

namespace Nx.Host.Tests.Omnichannel;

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
            Accounts = x,
            Commands = x,
            InboundEvents = x,
            InboundMessages = x,
            Conversations = x,
            Messages = x,
            OutboundMessages = x,
            ReactionJobs = x,
            Media = x,
            Proxies = x,
            Markers = new InMemoryConversationMarkerStore(x, x),
            GroupParticipants = new InMemoryGroupParticipantStore(x),
            PollActions = new InMemoryChannelPollActionStore(x),
            FriendRequests = new InMemoryChannelFriendRequestStore(),
            FriendInvites = Substitute.For<IChannelFriendInviteStore>(),
            CareReports = Substitute.For<ICareReportStore>(),
            CustomerList = new InMemoryCustomerListStore(),
            CustomerBook = new InMemoryCustomerBookStore(),
            InboxFilters = new InMemoryInboxFilterStore(),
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
        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        AudienceResolver audience = new(_omniStore, _routingStore);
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

                _notifiers = realtime.Notifiers;
                return new HostServices
                {
                    Identity = identity,
                    Omnichannel = OmnichannelComposition.CreateOmnichannelServices(
                        AllStores(_omniStore),
                        _identityStore,
                        realtime.Notifiers.Conversations,
                        _time,
                        NullLogger.Instance,
                        AllRoutingStores(_routingStore),
                        null,
                        new InMemoryOmnichannelStore()),
                    OmnichannelRouting = OmnichannelComposition.CreateRoutingService(
                        AllStores(_omniStore),
                        AllRoutingStores(_routingStore),
                        _identityStore,
                        realtime.Notifiers.Conversations,
                        realtime.Notifiers.Routing,
                        new ConnectionRegistryAgentPresence(realtime.Registry),
                        NullLoggerFactory.Instance),
                };
            },
            audience: audience)).ConfigureAwait(false);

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

            Nx.Socket.Omnichannel.Conversations.SyncConversationOutcome page = await agent1.ChannelMessages.SyncConversationAsync(conversationId, 0, 10).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, page.Status);
            Assert.True(page.Cursor > 0);
            Assert.Equal(page.Messages[^1].ModSeq, page.Cursor);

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

    [Theory]
    [InlineData(VisibilityMode.All)]
    [InlineData(VisibilityMode.AssignedAndUnassigned)]
    [InlineData(VisibilityMode.AssignedOnly)]
    public async Task AssigneeChange_TellsOnlyThoseWhoLoseTheConversationThatItLeft(VisibilityMode mode)
    {
        SocketSession owner = this.CreateClient();
        SocketSession agent1 = this.CreateClient();
        SocketSession agent2 = this.CreateClient();
        SocketSession plain = this.CreateClient();
        try
        {
            await SignInAsync(owner, "route-a", "owner@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent1, "route-a", "agent1@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent2, "route-a", "agent2@route-a.vn").ConfigureAwait(true);
            await SignInAsync(plain, "route-a", "plain@route-a.vn").ConfigureAwait(true);

            WireOmni.Routing.RoutingSettingsWire settings = new()
            {
                ChannelAccountId = _accountId,
                Mode = RoutingMode.Manual,
                Visibility = mode,
                OnlinePolicy = OnlinePolicy.IgnoreOnline,
            };
            using MutationResult saved = await CallAsync<SetRoutingSettings, MutationResult>(owner, p => p.Settings = settings).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, saved.Status);
            Guid conversationId = await this.IngestInboundAsync("thread-r", "r1", "Xin chào").ConfigureAwait(true);

            SocketSession[] everyone = [owner, agent1, agent2, plain];
            using ConversationPushes ownerPushes = new(owner, conversationId);
            using ConversationPushes agent1Pushes = new(agent1, conversationId);
            using ConversationPushes agent2Pushes = new(agent2, conversationId);
            using ConversationPushes plainPushes = new(plain, conversationId);
            ConversationPushes[] pushes = [ownerPushes, agent1Pushes, agent2Pushes, plainPushes];

            // What the inbound message itself pushed is not part of the check.
            await PassAllAsync(everyone).ConfigureAwait(true);
            foreach (ConversationPushes item in pushes)
            {
                _ = item.Take();
            }

            // Unassigned to agent 1: only an unassigned-queue reader other than agent 1 loses it.
            await AssignAsync(owner, everyone, conversationId, _agent1.Value).ConfigureAwait(true);
            string agent2Gets = mode == VisibilityMode.All ? "change" : mode == VisibilityMode.AssignedAndUnassigned ? "removal" : "";
            AssertPushes(pushes, ["change", "change", agent2Gets, ""]);

            // Agent 1 to agent 2: agent 1 loses it wherever assignment decides who sees it.
            await AssignAsync(owner, everyone, conversationId, _agent2.Value).ConfigureAwait(true);
            AssertPushes(pushes, mode == VisibilityMode.All
                ? ["change", "change", "change", ""]
                : ["change", "removal", "change", ""]);

            // The same assignees again and an ordinary message tell nobody that it left.
            await AssignAsync(owner, everyone, conversationId, _agent2.Value).ConfigureAwait(true);
            _ = await this.IngestInboundAsync("thread-r", "r2", "Còn ai không").ConfigureAwait(true);
            await PassAllAsync(everyone).ConfigureAwait(true);
            foreach (ConversationPushes item in pushes)
            {
                Assert.True(item.Take() is "change" or "", "nobody loses the conversation when its assignees do not change");
            }
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent1.DisposeAsync().ConfigureAwait(true);
            await agent2.DisposeAsync().ConfigureAwait(true);
            await plain.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReopenedAndRoutedAtOnce_OnlyAnEarlierAssigneeWhoLostItIsTold(bool toAnother)
    {
        SocketSession owner = this.CreateClient();
        SocketSession agent1 = this.CreateClient();
        SocketSession agent2 = this.CreateClient();
        try
        {
            await SignInAsync(owner, "route-a", "owner@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent1, "route-a", "agent1@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent2, "route-a", "agent2@route-a.vn").ConfigureAwait(true);
            await this.RouteRoundRobinAsync(owner, _agent1).ConfigureAwait(true);
            Guid conversationId = await this.IngestInboundAsync("thread-o", "o1", "Xin chào").ConfigureAwait(true);
            ConversationRecord held = (await _omniStore.GetConversationAsync(_organization, conversationId).ConfigureAwait(true))!;
            Assert.Equal([_agent1.Value], held.AssigneeMemberIds);
            _omniStore.SeedConversation(held with { State = ConversationState.Resolved }, "Khách Hàng");
            if (toAnother)
            {
                await this.RouteRoundRobinAsync(owner, _agent2).ConfigureAwait(true);
            }

            SocketSession[] everyone = [owner, agent1, agent2];
            using ConversationPushes agent1Pushes = new(agent1, conversationId);
            using ConversationPushes agent2Pushes = new(agent2, conversationId);
            await PassAllAsync(everyone).ConfigureAwait(true);
            _ = agent1Pushes.Take();
            _ = agent2Pushes.Take();

            _ = await this.IngestInboundAsync("thread-o", "o2", "Quay lại đây").ConfigureAwait(true);
            await PassAllAsync(everyone).ConfigureAwait(true);

            ConversationRecord reopened = (await _omniStore.GetConversationAsync(_organization, conversationId).ConfigureAwait(true))!;
            Assert.Equal(ConversationState.Open, reopened.State);
            Assert.Equal([toAnother ? _agent2.Value : _agent1.Value], reopened.AssigneeMemberIds);
            AssertPushes([agent1Pushes, agent2Pushes], toAnother ? ["removal", "change"] : ["change", ""]);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent1.DisposeAsync().ConfigureAwait(true);
            await agent2.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ANewConversationTakenAtOnce_TellsNobodyThatItLeft()
    {
        SocketSession owner = this.CreateClient();
        SocketSession agent2 = this.CreateClient();
        try
        {
            await SignInAsync(owner, "route-a", "owner@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent2, "route-a", "agent2@route-a.vn").ConfigureAwait(true);
            await this.RouteRoundRobinAsync(owner, _agent1).ConfigureAwait(true);
            int removals = 0;
            using IDisposable subscription = agent2.Conversations.SubscribeConversationRemoved(_ => Interlocked.Increment(ref removals));

            _ = await this.IngestInboundAsync("thread-new", "n1", "Xin chào").ConfigureAwait(true);
            await SocketFence.PassAsync(agent2).ConfigureAwait(true);

            Assert.Equal(0, removals);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent2.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AWaitingConversationTakenByItsNextMessage_IsTakenFromTheOtherReaders()
    {
        SocketSession owner = this.CreateClient();
        SocketSession agent1 = this.CreateClient();
        SocketSession agent2 = this.CreateClient();
        try
        {
            await SignInAsync(owner, "route-a", "owner@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent1, "route-a", "agent1@route-a.vn").ConfigureAwait(true);
            await SignInAsync(agent2, "route-a", "agent2@route-a.vn").ConfigureAwait(true);
            await this.SaveRoutingAsync(owner, RoutingMode.Manual, []).ConfigureAwait(true);
            Guid conversationId = await this.IngestInboundAsync("thread-w", "w1", "Xin chào").ConfigureAwait(true);
            await this.RouteRoundRobinAsync(owner, _agent1).ConfigureAwait(true);

            SocketSession[] everyone = [owner, agent1, agent2];
            using ConversationPushes agent1Pushes = new(agent1, conversationId);
            using ConversationPushes agent2Pushes = new(agent2, conversationId);
            await PassAllAsync(everyone).ConfigureAwait(true);
            _ = agent1Pushes.Take();
            _ = agent2Pushes.Take();

            _ = await this.IngestInboundAsync("thread-w", "w2", "Còn ai không").ConfigureAwait(true);
            await PassAllAsync(everyone).ConfigureAwait(true);

            AssertPushes([agent1Pushes, agent2Pushes], ["change", "removal"]);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent1.DisposeAsync().ConfigureAwait(true);
            await agent2.DisposeAsync().ConfigureAwait(true);
        }
    }

    private Task RouteRoundRobinAsync(SocketSession owner, MemberId agent)
        => this.SaveRoutingAsync(owner, RoutingMode.RoundRobin, [new WireOmni.Routing.RoutingAgentWire { MemberId = agent.Value, Weight = 1, SortOrder = 0 }]);

    private async Task SaveRoutingAsync(SocketSession owner, RoutingMode mode, WireOmni.Routing.RoutingAgentWire[] agents)
    {
        WireOmni.Routing.RoutingSettingsWire settings = new()
        {
            ChannelAccountId = _accountId,
            Mode = mode,
            Visibility = VisibilityMode.AssignedAndUnassigned,
            OnlinePolicy = OnlinePolicy.IgnoreOnline,
            KeepReturningCustomerAgent = true,
            Agents = agents,
        };
        using MutationResult saved = await CallAsync<SetRoutingSettings, MutationResult>(owner, p => p.Settings = settings).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, saved.Status);
    }

    private static async Task AssignAsync(SocketSession manager, SocketSession[] everyone, Guid conversationId, Guid assignee)
    {
        await PassAllAsync(everyone).ConfigureAwait(false);
        using MutationResult result = await CallAsync<SetConversationAssignees, MutationResult>(manager, p =>
        {
            p.ConversationId = conversationId;
            p.AssigneeMemberIds = [assignee];
        }).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, result.Status);
        await PassAllAsync(everyone).ConfigureAwait(false);
    }

    private static async Task PassAllAsync(SocketSession[] sessions)
    {
        foreach (SocketSession session in sessions)
        {
            await SocketFence.PassAsync(session).ConfigureAwait(false);
        }
    }

    /// <summary>Checks what each client got since the last check: a change, a removal, or neither.</summary>
    private static void AssertPushes(ConversationPushes[] pushes, string[] expected)
    {
        List<string> actual = [];
        foreach (ConversationPushes item in pushes)
        {
            actual.Add(item.Take());
        }

        Assert.Equal(expected, actual);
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
            _notifiers.Contacts, Substitute.For<IDealRealtimeNotifier>(),
            _time,
            TimeSpan.FromMinutes(30),
            NullLogger.Instance,
            routing, Substitute.For<IInboxStore>());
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

    /// <summary>Records which of the two conversation pushes one client got for one conversation.</summary>
    private sealed class ConversationPushes : IDisposable
    {
        private readonly IDisposable _changes;
        private readonly IDisposable _removals;
        private int _changed;
        private int _removed;

        public ConversationPushes(SocketSession session, Guid conversationId)
        {
            _changes = session.Subscribe<ConversationChangedEvent>(e =>
            {
                if (e.Conversation.ConversationId == conversationId)
                {
                    _ = Interlocked.Increment(ref _changed);
                }
            });
            _removals = session.Conversations.SubscribeConversationRemoved(id =>
            {
                if (id == conversationId)
                {
                    _ = Interlocked.Increment(ref _removed);
                }
            });
        }

        /// <summary>What arrived since the last call: "change", "removal", "both" or nothing.</summary>
        public string Take()
        {
            bool changed = Interlocked.Exchange(ref _changed, 0) > 0;
            bool removed = Interlocked.Exchange(ref _removed, 0) > 0;
            if (changed && removed)
            {
                return "both";
            }

            return changed ? "change" : removed ? "removal" : string.Empty;
        }

        public void Dispose()
        {
            _changes.Dispose();
            _removals.Dispose();
        }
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
