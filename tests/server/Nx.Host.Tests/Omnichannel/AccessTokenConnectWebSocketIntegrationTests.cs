// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.C2S;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Security;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;
using WireOmni = Nx.Contracts.Omnichannel;

namespace Nx.Host.Tests.Omnichannel;

/// <summary>Real WebSocket tests for <c>ConnectAccessTokenAccount</c> (0x400C): write-only token, permissions, tenancy and disconnect.</summary>
[Collection("NxHostWebSocket")]
public sealed class AccessTokenConnectWebSocketIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";
    private const string PageId = "123456789";
    private const string PageName = "Shop Page";
    private const string Token = "EAAFAKE.page_token~value-1";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryOmnichannelStore _omniStore = new();

    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private ChaChaPageTokenProtector? _protector;
    private Uri _wsUri = new("ws://127.0.0.1:57351/ws/");
    private string _serverPublicKeyHex = string.Empty;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        _protector?.Dispose();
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
    public async Task Manager_ConnectsAPage_ListShowsItWithoutTokenOrPageId_AndDisconnectDisablesIt()
    {
        await this.StartHostAsync(withProtector: true).ConfigureAwait(true);
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner, "fb-a", "owner@fb-a.vn").ConfigureAwait(true);

            using MutationResult connected = await CallAsync<ConnectAccessTokenAccount, MutationResult>(owner, ConnectPopulate(PageId, PageName, Token)).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, connected.Status);
            Assert.Equal(OmnichannelOpCode.ConnectAccessTokenAccount, connected.RequestOpCode);

            using ListChannelAccountsReply list = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(owner, static _ => { }).ConfigureAwait(true);
            WireOmni.Accounts.ChannelAccountWire account = Assert.Single(list.Accounts);
            Assert.Equal(ChannelKind.FacebookPage, account.Kind);
            Assert.Equal(ChannelAccountState.Active, account.State);
            Assert.Equal(PageName, account.DisplayName);
            byte[] bytes = [.. list.Serialize()];
            Assert.True(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Token)) < 0);
            Assert.True(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(PageId)) < 0);
            byte[] connectedBytes = [.. connected.Serialize()];
            Assert.True(connectedBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Token)) < 0);

            using MutationResult disconnected = await CallAsync<DisconnectChannelAccount, MutationResult>(owner, p => p.ChannelAccountId = account.ChannelAccountId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, disconnected.Status);

            using ListChannelAccountsReply after = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(owner, static _ => { }).ConfigureAwait(true);
            Assert.Equal(ChannelAccountState.Disabled, Assert.Single(after.Accounts).State);

            using MutationResult reconnect = await CallAsync<ReconnectChannelAccount, MutationResult>(owner, p => p.ChannelAccountId = account.ChannelAccountId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Invalid, reconnect.Status);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MemberWithoutThePermission_IsForbidden_AndNothingIsStored()
    {
        await this.StartHostAsync(withProtector: true).ConfigureAwait(true);
        SocketSession agent = this.CreateClient();
        try
        {
            await SignInAsync(agent, "fb-a", "agent@fb-a.vn").ConfigureAwait(true);

            using MutationResult result = await CallAsync<ConnectAccessTokenAccount, MutationResult>(agent, ConnectPopulate(PageId, PageName, Token)).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, result.Status);
            Assert.Equal(OmnichannelOpCode.ConnectAccessTokenAccount, result.RequestOpCode);
        }
        finally
        {
            await agent.DisposeAsync().ConfigureAwait(true);
        }

        OrganizationId organization = await this.OrganizationAsync("fb-a").ConfigureAwait(true);
        Assert.Empty(await _omniStore.ListChannelAccountsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task HostWithoutAProtector_AnswersUnavailable_AndStoresNothing()
    {
        await this.StartHostAsync(withProtector: false).ConfigureAwait(true);
        SocketSession owner = this.CreateClient();
        try
        {
            await SignInAsync(owner, "fb-a", "owner@fb-a.vn").ConfigureAwait(true);

            using MutationResult result = await CallAsync<ConnectAccessTokenAccount, MutationResult>(owner, ConnectPopulate(PageId, PageName, Token)).ConfigureAwait(true);

            Assert.Equal(OpStatus.Unavailable, result.Status);
        }
        finally
        {
            await owner.DisposeAsync().ConfigureAwait(true);
        }

        Assert.Empty(await _omniStore.ListChannelAccountsAsync(await this.OrganizationAsync("fb-a").ConfigureAwait(true)).ConfigureAwait(true));
    }

    [Fact]
    public async Task OtherOrganization_CannotDisconnectOrReuseThePage()
    {
        await this.StartHostAsync(withProtector: true).ConfigureAwait(true);
        SocketSession ownerA = this.CreateClient();
        SocketSession ownerB = this.CreateClient();
        try
        {
            await SignInAsync(ownerA, "fb-a", "owner@fb-a.vn").ConfigureAwait(true);
            await SignInAsync(ownerB, "fb-b", "owner@fb-b.vn").ConfigureAwait(true);
            using MutationResult connected = await CallAsync<ConnectAccessTokenAccount, MutationResult>(ownerA, ConnectPopulate(PageId, PageName, Token)).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, connected.Status);
            using ListChannelAccountsReply list = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(ownerA, static _ => { }).ConfigureAwait(true);
            Guid accountId = Assert.Single(list.Accounts).ChannelAccountId;

            using MutationResult foreignDisconnect = await CallAsync<DisconnectChannelAccount, MutationResult>(ownerB, p => p.ChannelAccountId = accountId).ConfigureAwait(true);
            using MutationResult conflict = await CallAsync<ConnectAccessTokenAccount, MutationResult>(ownerB, ConnectPopulate(PageId, "Other", "EAAFAKE.other")).ConfigureAwait(true);

            Assert.Equal(OpStatus.NotFound, foreignDisconnect.Status);
            Assert.Equal(OpStatus.Conflict, conflict.Status);
            using ListChannelAccountsReply listB = await CallAsync<ListChannelAccounts, ListChannelAccountsReply>(ownerB, static _ => { }).ConfigureAwait(true);
            Assert.Empty(listB.Accounts);
            Assert.Equal(ChannelAccountState.Active, (await _omniStore.GetChannelAccountAsync(await this.OrganizationAsync("fb-a").ConfigureAwait(true), accountId).ConfigureAwait(true))!.State);
        }
        finally
        {
            await ownerA.DisposeAsync().ConfigureAwait(true);
            await ownerB.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static Action<ConnectAccessTokenAccount> ConnectPopulate(string pageId, string name, string token)
        => p =>
        {
            p.ChannelAccountId = Guid.Empty;
            p.Kind = ChannelKind.FacebookPage;
            p.ExternalAccountId = pageId;
            p.DisplayName = name;
            p.AccessToken = token;
        };

    private async Task<OrganizationId> OrganizationAsync(string slug)
    {
        OrganizationRecord? organization = await _identityStore.GetOrganizationBySlugAsync(slug).ConfigureAwait(false);
        return organization!.Id;
    }

    private async Task StartHostAsync(bool withProtector)
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-fbpage-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        DateTimeOffset now = _time.GetUtcNow();

        OrganizationId organizationA = OrganizationId.NewVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        await this.SeedOrganizationAsync(organizationA, "fb-a", now).ConfigureAwait(false);
        await this.SeedOrganizationAsync(organizationB, "fb-b", now).ConfigureAwait(false);
        await this.SeedMemberAsync(organizationA, "owner@fb-a.vn", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(organizationA, "agent@fb-a.vn", OrganizationRole.Member, SystemRoleCatalog.OmniAgentSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(organizationB, "owner@fb-b.vn", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, now).ConfigureAwait(false);

        if (withProtector)
        {
            byte[] key = new byte[32];
            for (int i = 0; i < key.Length; i++)
            {
                key[i] = (byte)(i + 5);
            }

            Assert.True(ChaChaPageTokenProtector.TryCreate(Convert.ToBase64String(key), out _protector));
        }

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

        InMemoryRoutingStore routing = new(_omniStore, _time);
        OmnichannelStores stores = new()
        {
            Accounts = _omniStore,
            Commands = _omniStore,
            InboundEvents = _omniStore,
            InboundMessages = _omniStore,
            Conversations = _omniStore,
            Messages = _omniStore,
            OutboundMessages = _omniStore,
            ReactionJobs = _omniStore,
            Media = _omniStore,
            Proxies = _omniStore,
            Markers = new InMemoryConversationMarkerStore(_omniStore, _omniStore),
            GroupParticipants = new InMemoryGroupParticipantStore(_omniStore),
            PollActions = new InMemoryChannelPollActionStore(_omniStore),
            FriendRequests = new InMemoryChannelFriendRequestStore(),
            FriendInvites = Substitute.For<IChannelFriendInviteStore>(),
            CareReports = Substitute.For<ICareReportStore>(),
            CustomerList = new InMemoryCustomerListStore(),
            CustomerBook = new InMemoryCustomerBookStore(),
            InboxFilters = new InMemoryInboxFilterStore(),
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
                        stores,
                        _identityStore,
                        realtime.Notifiers.Conversations,
                        _time,
                        NullLogger.Instance,
                        new RoutingStores { Settings = routing, Availability = routing, AutoAssign = routing, Queue = routing },
                        _protector,
                        _omniStore),
                };
            },
            audience: new EveryoneAudienceResolver())).ConfigureAwait(false);

        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
    }

    private static async Task<TReply> CallAsync<TRequest, TReply>(SocketSession session, Action<TRequest> populate)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
    {
        using PacketScope<TRequest> lease = PacketFactory<TRequest>.Acquire();
        populate(lease.Value);
        return await session.RequestAsync<TReply>(lease.Value).ConfigureAwait(false);
    }

    private static async Task SignInAsync(SocketSession session, string organizationSlug, string email)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        SignInWithPasswordOutcome complete = await session.DeviceSessions.SignInWithPasswordAsync(organizationSlug, email, Password, Guid.NewGuid(), "FbTestDevice").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, complete.Status);
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "fb-e2e",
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

    private async Task SeedMemberAsync(OrganizationId organizationId, string email, OrganizationRole role, string roleSlug, DateTimeOffset now)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await _identityStore.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
        RoleId roleId = roles.First(r => string.Equals(r.Slug, roleSlug, StringComparison.Ordinal)).Id;
        MemberId memberId = MemberId.NewVersion7();
        await _identityStore.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = "Member",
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
