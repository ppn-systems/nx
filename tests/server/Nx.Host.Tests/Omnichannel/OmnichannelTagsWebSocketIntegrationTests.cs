// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Pooling;
using Nalix.Codec.Security.Hashing;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Application.Omnichannel.QuickReplies;
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.QuickReplies.C2S;
using Nx.Contracts.Omnichannel.QuickReplies.S2C;
using Nx.Contracts.Omnichannel.Tags.C2S;
using Nx.Contracts.Omnichannel.Tags.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Handlers.Mapping;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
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
/// End-to-end Nalix WebSocket tests for the omnichannel tag and quick-reply opcodes, backed by the in-memory stores:
/// at least one allowed and one forbidden case per handler class (the full per-opcode matrix lives in the service tests),
/// plus the wire mapping of <c>TagIds</c> on conversation summaries.
/// </summary>
[Collection("NxHostWebSocket")]
public sealed class OmnichannelTagsWebSocketIntegrationTests : IAsyncLifetime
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
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57352/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _organization;
    private MemberId _owner;
    private MemberId _agent;
    private MemberId _plain;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-omni-tags-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        _organization = OrganizationId.NewVersion7();
        _owner = MemberId.NewVersion7();
        _agent = MemberId.NewVersion7();
        _plain = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        await this.SeedOrganizationAsync(_organization, "tags-a", now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organization, _owner, "owner@tags-a.vn", "Owner", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organization, _agent, "agent@tags-a.vn", "Agent", OrganizationRole.Member, SystemRoleCatalog.OmniAgentSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organization, _plain, "plain@tags-a.vn", "Plain", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);

        InMemoryRoutingStore routingStore = new(_omniStore, _time);
        _omniStore.Routing = routingStore;
        InMemoryTagStore tagStore = new(_omniStore);
        InMemoryQuickReplyStore quickReplyStore = new();
        InMemoryStorageObjectStore storage = new();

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
                    Omnichannel = OmnichannelComposition.CreateOmnichannelServices(
                        AllStores(_omniStore),
                        _identityStore,
                        realtime.Notifiers.Conversations,
                        _time,
                        NullLogger.Instance,
                        new RoutingStores
                        {
                            Settings = routingStore,
                            Availability = routingStore,
                            AutoAssign = routingStore,
                            Queue = routingStore,
                        },
                        null,
                        new InMemoryOmnichannelStore()),
                    OmnichannelTags = new TagService(
                        tagStore,
                        new InMemoryInboxStore(_omniStore),
                        _identityStore,
                        realtime.Notifiers.Conversations,
                        realtime.Notifiers.Catalogs,
                        _time,
                        NullLogger<TagService>.Instance),
                    OmnichannelQuickReplies = new QuickReplyService(
                        quickReplyStore,
                        storage,
                        _identityStore,
                        realtime.Notifiers.Catalogs,
                        _time,
                        NullLogger<QuickReplyService>.Instance),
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
    public async Task TagOpcodes_MemberWithoutOmnichannelPermissions_AreForbidden()
    {
        SocketSession plain = this.CreateClient();
        try
        {
            await SignInAsync(plain, "tags-a", "plain@tags-a.vn").ConfigureAwait(true);

            await ExpectForbiddenAsync<ListTags>(plain, OmnichannelOpCode.ListTags, static _ => { }).ConfigureAwait(true);
            await ExpectForbiddenAsync<UpsertTag>(plain, OmnichannelOpCode.UpsertTag, static p => p.Name = "VIP").ConfigureAwait(true);
            await ExpectForbiddenAsync<ArchiveTag>(plain, OmnichannelOpCode.ArchiveTag, static p => p.TagId = Guid.CreateVersion7()).ConfigureAwait(true);
            await ExpectForbiddenAsync<SetConversationTags>(plain, OmnichannelOpCode.SetConversationTags, static p => p.ConversationId = Guid.CreateVersion7()).ConfigureAwait(true);
            await ExpectForbiddenAsync<BulkTagConversations>(plain, OmnichannelOpCode.BulkTagConversations, static p => p.ConversationIds = [Guid.CreateVersion7()]).ConfigureAwait(true);
        }
        finally
        {
            await plain.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Agent_CanListTags_ButCannotManageTheCatalog_AndOwnerCan()
    {
        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "tags-a", "owner@tags-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "tags-a", "agent@tags-a.vn").ConfigureAwait(true);

            using UpsertTagReply created = await CallAsync<UpsertTag, UpsertTagReply>(owner, static p => p.Name = "VIP").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, created.Status);
            Assert.NotEqual(Guid.Empty, created.TagId);

            await ExpectForbiddenAsync<UpsertTag>(agent, OmnichannelOpCode.UpsertTag, static p => p.Name = "Hijack").ConfigureAwait(true);
            await ExpectForbiddenAsync<ArchiveTag>(agent, OmnichannelOpCode.ArchiveTag, p => p.TagId = created.TagId).ConfigureAwait(true);

            using ListTagsReply list = await CallAsync<ListTags, ListTagsReply>(agent, static _ => { }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, list.Status);
            Assert.Equal("VIP", Assert.Single(list.Tags).Name);

            using MutationResult bulk = await CallAsync<BulkTagConversations, MutationResult>(owner, p => { p.ConversationIds = [Guid.CreateVersion7()]; p.AddTagIds = [created.TagId]; }).ConfigureAwait(true);
            Assert.Equal(OmnichannelOpCode.BulkTagConversations, bulk.RequestOpCode);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task QuickReplyOpcodes_MemberWithoutOmnichannelPermissions_AreForbidden()
    {
        SocketSession plain = this.CreateClient();
        try
        {
            await SignInAsync(plain, "tags-a", "plain@tags-a.vn").ConfigureAwait(true);

            await ExpectForbiddenAsync<ListQuickReplies>(plain, OmnichannelOpCode.ListQuickReplies, static _ => { }).ConfigureAwait(true);
            await ExpectForbiddenAsync<UpsertQuickReplyTemplate>(plain, OmnichannelOpCode.UpsertQuickReplyTemplate, static p => p.QuickReply = new WireOmni.QuickReplies.QuickReplyWire { Title = "x", Body = "y" }).ConfigureAwait(true);
            await ExpectForbiddenAsync<DeleteQuickReplyTemplate>(plain, OmnichannelOpCode.DeleteQuickReplyTemplate, static p => p.QuickReplyId = Guid.CreateVersion7()).ConfigureAwait(true);
        }
        finally
        {
            await plain.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Agent_ManagesOnlyPersonalQuickReplies_AndOwnerManagesOrganizationReplies()
    {
        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "tags-a", "owner@tags-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "tags-a", "agent@tags-a.vn").ConfigureAwait(true);

            // The packet floor is conversation.read; the organization scope is refused by the service for the agent.
            using UpsertQuickReplyTemplateReply organizationReplyByAgent = await CallAsync<UpsertQuickReplyTemplate, UpsertQuickReplyTemplateReply>(
                agent,
                static p => p.QuickReply = new WireOmni.QuickReplies.QuickReplyWire { Scope = QuickReplyScope.Organization, Shortcut = "chao", Title = "Chào", Body = "Xin chào anh/chị" }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, organizationReplyByAgent.Status);

            using UpsertQuickReplyTemplateReply personal = await CallAsync<UpsertQuickReplyTemplate, UpsertQuickReplyTemplateReply>(
                agent,
                static p => p.QuickReply = new WireOmni.QuickReplies.QuickReplyWire { Scope = QuickReplyScope.Personal, Shortcut = "cam-on", Title = "Cảm ơn", Body = "Cảm ơn anh/chị" }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, personal.Status);

            using UpsertQuickReplyTemplateReply organizationReply = await CallAsync<UpsertQuickReplyTemplate, UpsertQuickReplyTemplateReply>(
                owner,
                static p => p.QuickReply = new WireOmni.QuickReplies.QuickReplyWire { Scope = QuickReplyScope.Organization, Shortcut = "chao", Title = "Chào", Body = "Xin chào anh/chị" }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, organizationReply.Status);

            // The owner never sees the agent's personal reply; the agent sees both.
            using ListQuickRepliesReply ownerList = await CallAsync<ListQuickReplies, ListQuickRepliesReply>(owner, static _ => { }).ConfigureAwait(true);
            using ListQuickRepliesReply agentList = await CallAsync<ListQuickReplies, ListQuickRepliesReply>(agent, static _ => { }).ConfigureAwait(true);
            Assert.Equal("Chào", Assert.Single(ownerList.QuickReplies).Title);
            Assert.Equal(2, agentList.QuickReplies.Length);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
            await agent.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public void ConversationSummaryMapping_CarriesTagIds_ForListSyncAndGroupEvents()
    {
        Guid tagA = Guid.CreateVersion7();
        Guid tagB = Guid.CreateVersion7();
        ConversationSummary summary = new()
        {
            Conversation = new ConversationRecord
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ChannelAccountId = Guid.CreateVersion7(),
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "t",
                State = ConversationState.Open,
                AssigneeMemberIds = [],
                PreviousAssigneeMemberIds = [],
            },
            TagIds = [tagA, tagB],
        };

        Assert.Equal([tagA, tagB], ConversationWireMapper.ToWire(summary).TagIds);
        Assert.Equal([tagA, tagB], ConversationWireMapper.ToGroupEventWire(summary).TagIds);
        Assert.Empty(ConversationWireMapper.ToWire(summary with { TagIds = [] }).TagIds);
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
            "OmniTagsTestDevice").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, complete.Status);
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "omni-tags-e2e",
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
}
