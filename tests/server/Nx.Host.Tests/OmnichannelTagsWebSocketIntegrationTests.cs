// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Pooling;
using Nalix.Codec.Security.Hashing;
using Nx.Application.Identity;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.QuickReplies;
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Handlers.Internal;
using Nx.Handlers.Omnichannel;
using Nx.Host.Configuration;
using Nx.Server.TestDoubles;
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Xunit;
using WireOmni = Nx.Contracts.Omnichannel;

namespace Nx.Host.Tests;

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
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57352/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _org;
    private MemberId _owner;
    private MemberId _agent;
    private MemberId _plain;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-omni-tags-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        _org = OrganizationId.NewVersion7();
        _owner = MemberId.NewVersion7();
        _agent = MemberId.NewVersion7();
        _plain = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        await this.SeedOrganizationAsync(_org, "tags-a", now).ConfigureAwait(false);
        await this.SeedMemberAsync(_org, _owner, "owner@tags-a.vn", "Owner", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_org, _agent, "agent@tags-a.vn", "Agent", OrganizationRole.Member, SystemRoleCatalog.OmniAgentSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_org, _plain, "plain@tags-a.vn", "Plain", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);

        InMemoryOmniRoutingStore routingStore = new(_omniStore, _time);
        _omniStore.Routing = routingStore;
        InMemoryOmniTagStore tagStore = new(_omniStore);
        InMemoryOmniQuickReplyStore quickReplyStore = new();
        InMemoryStorageObjectStore storage = new();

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
                TestPbkdf2Config.EnsureFastIterations();
                OrganizationRbacService rbac = new(_identityStore, realtime, _time);
                IdentitySessionService service = new(
                    _identityStore,
                    authThrottle,
                    rbac,
                    realtime,
                    _time,
                    NullLogger<IdentitySessionService>.Instance);
                return (service, rbac, authThrottle.ClearConnection);
            },
            omnichannelFactory: notifier => new OmnichannelService(
                _omniStore,
                _identityStore,
                notifier,
                _time,
                NullLogger<OmnichannelService>.Instance,
                routingStore),
            omniTagFactory: notifier => new OmniTagService(
                new OmniQuickReplyContractRules(),
                tagStore,
                _omniStore,
                routingStore,
                _identityStore,
                notifier,
                _time,
                NullLogger<OmniTagService>.Instance),
            omniQuickReplyFactory: notifier => new OmniQuickReplyService(
                new OmniQuickReplyContractRules(),
                quickReplyStore,
                storage,
                _identityStore,
                notifier,
                _time,
                NullLogger<OmniQuickReplyService>.Instance));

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
    public async Task TagOpcodes_MemberWithoutOmnichannelPermissions_AreForbidden()
    {
        SocketSession plain = this.CreateClient();
        try
        {
            await SignInAsync(plain, "tags-a", "plain@tags-a.vn").ConfigureAwait(true);

            await ExpectForbiddenAsync<ListOmniTags>(plain, WireOmni.OmnichannelOpCode.ListOmniTags, static _ => { }).ConfigureAwait(true);
            await ExpectForbiddenAsync<UpsertOmniTag>(plain, WireOmni.OmnichannelOpCode.UpsertOmniTag, static p => p.Name = "VIP").ConfigureAwait(true);
            await ExpectForbiddenAsync<ArchiveOmniTag>(plain, WireOmni.OmnichannelOpCode.ArchiveOmniTag, static p => p.TagId = Guid.CreateVersion7()).ConfigureAwait(true);
            await ExpectForbiddenAsync<ReorderOmniTags>(plain, WireOmni.OmnichannelOpCode.ReorderOmniTags, static p => p.TagIds = [Guid.CreateVersion7()]).ConfigureAwait(true);
            await ExpectForbiddenAsync<SetOmniConversationTags>(plain, WireOmni.OmnichannelOpCode.SetOmniConversationTags, static p => p.ConversationId = Guid.CreateVersion7()).ConfigureAwait(true);
            await ExpectForbiddenAsync<BulkTagOmniConversations>(plain, WireOmni.OmnichannelOpCode.BulkTagOmniConversations, static p => p.ConversationIds = [Guid.CreateVersion7()]).ConfigureAwait(true);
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

            using UpsertOmniTagReply created = await CallAsync<UpsertOmniTag, UpsertOmniTagReply>(owner, static p => p.Name = "VIP").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, created.Status);
            Assert.NotEqual(Guid.Empty, created.TagId);

            await ExpectForbiddenAsync<UpsertOmniTag>(agent, WireOmni.OmnichannelOpCode.UpsertOmniTag, static p => p.Name = "Hijack").ConfigureAwait(true);
            await ExpectForbiddenAsync<ArchiveOmniTag>(agent, WireOmni.OmnichannelOpCode.ArchiveOmniTag, p => p.TagId = created.TagId).ConfigureAwait(true);
            await ExpectForbiddenAsync<ReorderOmniTags>(agent, WireOmni.OmnichannelOpCode.ReorderOmniTags, p => p.TagIds = [created.TagId]).ConfigureAwait(true);

            using ListOmniTagsReply list = await CallAsync<ListOmniTags, ListOmniTagsReply>(agent, static _ => { }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, list.Status);
            Assert.Equal("VIP", Assert.Single(list.Tags).Name);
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

            await ExpectForbiddenAsync<ListOmniQuickReplies>(plain, WireOmni.OmnichannelOpCode.ListOmniQuickReplies, static _ => { }).ConfigureAwait(true);
            await ExpectForbiddenAsync<UpsertOmniQuickReply>(plain, WireOmni.OmnichannelOpCode.UpsertOmniQuickReply, static p => p.QuickReply = new WireOmni.OmniQuickReplyWire { Title = "x", Body = "y" }).ConfigureAwait(true);
            await ExpectForbiddenAsync<DeleteOmniQuickReply>(plain, WireOmni.OmnichannelOpCode.DeleteOmniQuickReply, static p => p.QuickReplyId = Guid.CreateVersion7()).ConfigureAwait(true);
            await ExpectForbiddenAsync<UpsertOmniQuickReplyTopic>(plain, WireOmni.OmnichannelOpCode.UpsertOmniQuickReplyTopic, static p => p.Topic = new WireOmni.OmniQuickReplyTopicWire { Name = "x" }).ConfigureAwait(true);
            await ExpectForbiddenAsync<DeleteOmniQuickReplyTopic>(plain, WireOmni.OmnichannelOpCode.DeleteOmniQuickReplyTopic, static p => p.TopicId = Guid.CreateVersion7()).ConfigureAwait(true);
        }
        finally
        {
            await plain.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Agent_ManagesOnlyPersonalQuickReplies_AndOwnerManagesTopicsAndOrganizationReplies()
    {
        SocketSession owner = this.CreateClient();
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(owner, "tags-a", "owner@tags-a.vn").ConfigureAwait(true);
            await SignInAsync(agent, "tags-a", "agent@tags-a.vn").ConfigureAwait(true);

            // Topics need quick_reply.manage: denied for the agent, allowed for the owner.
            await ExpectForbiddenAsync<UpsertOmniQuickReplyTopic>(agent, WireOmni.OmnichannelOpCode.UpsertOmniQuickReplyTopic, static p => p.Topic = new WireOmni.OmniQuickReplyTopicWire { Name = "Giá" }).ConfigureAwait(true);
            using UpsertOmniQuickReplyTopicReply topic = await CallAsync<UpsertOmniQuickReplyTopic, UpsertOmniQuickReplyTopicReply>(
                owner,
                static p => p.Topic = new WireOmni.OmniQuickReplyTopicWire { Name = "Giá" }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, topic.Status);

            // The packet floor is conversation.read; the organization scope is refused by the service for the agent.
            using UpsertOmniQuickReplyReply orgReplyByAgent = await CallAsync<UpsertOmniQuickReply, UpsertOmniQuickReplyReply>(
                agent,
                static p => p.QuickReply = new WireOmni.OmniQuickReplyWire { Scope = WireOmni.OmniQuickReplyScope.Organization, Shortcut = "chao", Title = "Chào", Body = "Xin chào anh/chị" }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, orgReplyByAgent.Status);

            using UpsertOmniQuickReplyReply personal = await CallAsync<UpsertOmniQuickReply, UpsertOmniQuickReplyReply>(
                agent,
                static p => p.QuickReply = new WireOmni.OmniQuickReplyWire { Scope = WireOmni.OmniQuickReplyScope.Personal, Shortcut = "cam-on", Title = "Cảm ơn", Body = "Cảm ơn anh/chị" }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, personal.Status);

            using UpsertOmniQuickReplyReply orgReply = await CallAsync<UpsertOmniQuickReply, UpsertOmniQuickReplyReply>(
                owner,
                static p => p.QuickReply = new WireOmni.OmniQuickReplyWire { Scope = WireOmni.OmniQuickReplyScope.Organization, Shortcut = "chao", Title = "Chào", Body = "Xin chào anh/chị" }).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, orgReply.Status);

            // The owner never sees the agent's personal reply; the agent sees both.
            using ListOmniQuickRepliesReply ownerList = await CallAsync<ListOmniQuickReplies, ListOmniQuickRepliesReply>(owner, static _ => { }).ConfigureAwait(true);
            using ListOmniQuickRepliesReply agentList = await CallAsync<ListOmniQuickReplies, ListOmniQuickRepliesReply>(agent, static _ => { }).ConfigureAwait(true);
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
        OmniConversationSummary summary = new()
        {
            Conversation = new OmniConversationRecord
            {
                OrganizationId = _org,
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

        Assert.Equal([tagA, tagB], OmnichannelWireMapper.ToWire(summary).TagIds);
        Assert.Equal([tagA, tagB], OmnichannelWireMapper.ToGroupEventWire(summary).TagIds);
        Assert.Empty(OmnichannelWireMapper.ToWire(summary with { TagIds = [] }).TagIds);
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

    private static async Task SignInAsync(SocketSession session, string orgSlug, string email)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        SignInWithPasswordOutcome complete = await session.SignInWithPasswordAsync(
            orgSlug,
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

    private async Task SeedOrganizationAsync(OrganizationId org, string slug, DateTimeOffset now)
    {
        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = org,
            Slug = slug,
            Name = "Org " + slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);
        await _identityStore.EnsureSystemRolesSeededAsync(org, SystemRoleCatalog.CreateSystemRoles(org, now)).ConfigureAwait(false);
    }

    private async Task SeedMemberAsync(
        OrganizationId orgId,
        MemberId memberId,
        string email,
        string displayName,
        OrganizationRole role,
        string roleSlug,
        DateTimeOffset now)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await _identityStore.ListOrganizationRolesAsync(orgId).ConfigureAwait(false);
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
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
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
                OrganizationId = orgId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditActionKind.MemberProvisioned,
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
}
