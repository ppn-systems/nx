// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Tests.Chat;
using Nx.Application.Tests.Omnichannel;
using Nx.Application.Tests.Omnichannel.Routing;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Routing;
using Nx.Host.Composition;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Identity.Members;

/// <summary>Round-trip counts of the member target validation: one batched status read per request, however many candidates.</summary>
public sealed class MemberStatusBatchTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000c901"));
    private static readonly MemberId s_caller = new(Guid.Parse("01930000-0000-7000-8000-00000000c910"));
    private static readonly MemberId s_a = new(Guid.Parse("01930000-0000-7000-8000-00000000c911"));
    private static readonly MemberId s_b = new(Guid.Parse("01930000-0000-7000-8000-00000000c912"));
    private static readonly MemberId s_unknown = new(Guid.Parse("01930000-0000-7000-8000-00000000c9ff"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000c921");
    private static readonly Guid s_conversation = Guid.Parse("01930000-0000-7000-8000-00000000c931");

    // The caller gate reads the caller once (pinned by ZeroCandidates_ReadsOnlyTheCallerGate).
    private const int CallerGateGetMemberCalls = 1;

    [Fact]
    public async Task OpenChannel_TwoHundredDistinctActiveMembers_IsOneBatch()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await f.SeedCrowdAsync(200).ConfigureAwait(true);

        OpStatus status = await f.OpenChannelAsync(crowd).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, f.Directory.StatusBatchCalls);
        Assert.Equal(200, f.Directory.LastStatusIds.Count);
        Assert.Equal(CallerGateGetMemberCalls, f.Directory.GetMemberCalls);
    }

    [Fact]
    public async Task OpenChannel_TwoHundredAndOne_IsInvalid_WithoutAnyStatusRead()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await f.SeedCrowdAsync(201).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await f.OpenChannelAsync(crowd).ConfigureAwait(true));
        Assert.Equal(0, f.Directory.StatusBatchCalls);
    }

    [Fact]
    public async Task OpenChannel_EmptyIdFirst_IsInvalid_WithoutAnyStatusRead()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await f.OpenChannelAsync([MemberId.Empty, s_unknown]).ConfigureAwait(true));
        Assert.Equal(0, f.Directory.StatusBatchCalls);
    }

    [Fact]
    public async Task OpenChannel_UnknownThenEmpty_IsNotFound_AfterOneBatchOfOneId()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await f.OpenChannelAsync([s_unknown, MemberId.Empty]).ConfigureAwait(true));
        Assert.Equal(1, f.Directory.StatusBatchCalls);
        _ = Assert.Single(f.Directory.LastStatusIds);
    }

    [Fact]
    public async Task OpenChannel_DuplicateIds_AreLookedUpOnce_InCandidateOrder()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.OpenChannelAsync([s_a, s_a, s_b]).ConfigureAwait(true));
        Assert.Equal([s_a, s_b], f.Directory.LastStatusIds);
    }

    [Fact]
    public async Task OpenChannel_NoCandidates_DoesNotReadStatuses()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await f.OpenChannelAsync([]).ConfigureAwait(true));
        Assert.Equal(0, f.Directory.StatusBatchCalls);
    }

    [Fact]
    public async Task AddRoomMembers_FiftyMembers_IsOneBatch()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await f.SeedCrowdAsync(50).ConfigureAwait(true);
        f.Directory.Reset();

        Assert.Equal(OpStatus.Ok, await f.Chat.AddRoomMembersAsync(Fixture.ChatCtx(), f.Room, crowd).ConfigureAwait(true));
        Assert.Equal(1, f.Directory.StatusBatchCalls);
        Assert.Equal(50, f.Directory.LastStatusIds.Count);
    }

    [Fact]
    public async Task SetRoutingAgents_TwoHundredAgents_IsOneBatch()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await f.SeedCrowdAsync(200).ConfigureAwait(true);
        f.Directory.Reset();
        List<RoutingAgent> pool = [.. crowd.Select(static (m, i) => new RoutingAgent(m.Value, 1, i))];

        OpStatus status = await f.Routing
            .SetSettingsAsync(Fixture.OmniCtx(Permissions.OmnichannelChannelAccountManage), new SetRoutingSettingsCommand(new RoutingSettings { ChannelAccountId = s_account, Mode = RoutingMode.RoundRobin }, pool, false))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, f.Directory.StatusBatchCalls);
        Assert.Equal(200, f.Directory.LastStatusIds.Count);
    }

    [Fact]
    public async Task SetAssignees_TwentyAssignees_IsOneBatch()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await f.SeedCrowdAsync(20).ConfigureAwait(true);
        f.Directory.Reset();

        OpStatus status = await f.Omni
            .Assignment.SetAssigneesAsync(Fixture.OmniCtx(Permissions.OmnichannelConversationAssign), s_conversation, [.. crowd.Select(static m => m.Value)])
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, f.Directory.StatusBatchCalls);
        Assert.Equal(20, f.Directory.LastStatusIds.Count);
    }

    [Fact]
    public async Task SetChannelAccountManager_OneCandidate_IsOneBatch()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        f.Directory.Reset();

        OpStatus status = await f.Omni
            .AccountManager.SetChannelAccountManagerAsync(Fixture.OmniCtx(Permissions.OmnichannelChannelAccountManage), s_account, s_a.Value)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, f.Directory.StatusBatchCalls);
    }

    private sealed class CountingMemberDirectory : IMemberDirectoryReader
    {
        private readonly IMemberDirectoryReader _inner;

        public CountingMemberDirectory(IMemberDirectoryReader inner) => _inner = inner;

        public int GetMemberCalls { get; private set; }

        public int StatusBatchCalls { get; private set; }

        public IReadOnlyList<MemberId> LastStatusIds { get; private set; } = [];

        public void Reset()
        {
            this.GetMemberCalls = 0;
            this.StatusBatchCalls = 0;
            this.LastStatusIds = [];
        }

        public Task<MemberRecord?> FindMemberByEmailAsync(OrganizationId organizationId, string normalizedEmail, CancellationToken ct = default)
            => _inner.FindMemberByEmailAsync(organizationId, normalizedEmail, ct);

        public Task<MemberRecord?> GetMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        {
            this.GetMemberCalls++;
            return _inner.GetMemberAsync(organizationId, memberId, ct);
        }

        public Task<IReadOnlyDictionary<MemberId, StorageObjectId>> GetMemberPicturesAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
            => _inner.GetMemberPicturesAsync(organizationId, memberIds, ct);

        public Task<IReadOnlyDictionary<MemberId, MemberStatus>> GetMemberStatusesAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
        {
            this.StatusBatchCalls++;
            this.LastStatusIds = [.. memberIds];
            return _inner.GetMemberStatusesAsync(organizationId, memberIds, ct);
        }

        public Task<IReadOnlyList<AdminMemberRow>> ListMembersForAdminAsync(OrganizationId organizationId, DateTimeOffset nowUtc, CancellationToken ct = default)
            => _inner.ListMembersForAdminAsync(organizationId, nowUtc, ct);

        public Task<IReadOnlyList<MemberSearchRow>> SearchActiveMembersAsync(OrganizationId organizationId, string text, MemberSearchCursor? after, int limit, CancellationToken ct = default)
            => _inner.SearchActiveMembersAsync(organizationId, text, after, limit, ct);

    }

    private sealed class Fixture
    {
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
        private readonly InMemoryIdentityStore _identity = new();

        private Fixture() => this.Directory = new CountingMemberDirectory(_identity);

        public CountingMemberDirectory Directory { get; }

        public ChatTestServices Chat { get; private set; } = null!;

        public RoutingService Routing { get; private set; } = null!;

        public OmnichannelServices Omni { get; private set; } = null!;

        public RoomId Room { get; private set; }

        public static async Task<Fixture> CreateAsync()
        {
            Fixture f = new();
            await f.InitializeAsync().ConfigureAwait(false);
            return f;
        }

        public static RequestContext ChatCtx()
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(s_organization, DateTimeOffset.UtcNow);
            OrganizationRoleDefinition[] member = [.. roles.Where(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
            return new RequestContext(
                s_organization,
                s_caller,
                DeviceSessionId.NewVersion7(),
                Guid.NewGuid(),
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                EffectivePermissionSet.FromDefinitions(member),
                1,
                77,
                CancellationToken.None);
        }

        public static RequestContext OmniCtx(params string[] permissions)
            => new()
            {
                OrganizationId = s_organization,
                MemberId = s_caller,
                ConnectionKey = 1,
                Permissions = EffectivePermissionSet.FromDefinitions(
                [
                    new OrganizationRoleDefinition
                    {
                        OrganizationId = s_organization,
                        Id = RoleId.NewVersion7(),
                        Slug = "test",
                        DisplayName = "Test",
                        Priority = 10,
                        AuthorityTier = PermissionLevel.USER,
                        IsSystem = false,
                        Permissions = [.. permissions],
                        Inherits = [],
                        CreatedAt = DateTimeOffset.UnixEpoch,
                    },
                ]),
            };

        public async Task<List<MemberId>> SeedCrowdAsync(int count)
        {
            List<MemberId> ids = [];
            for (int i = 0; i < count; i++)
            {
                MemberId id = MemberId.NewVersion7();
                await this.SeedMemberAsync(s_organization, id).ConfigureAwait(false);
                ids.Add(id);
            }

            return ids;
        }

        public async Task<OpStatus> OpenChannelAsync(IReadOnlyList<MemberId> ids)
        {
            this.Directory.Reset();
            OpenRoomResult result = await this.Chat
                .CreateChannelAsync(ChatCtx(), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "batch-" + Guid.NewGuid().ToString("N"), InitialMemberIds = ids })
                .ConfigureAwait(false);
            return result.Status;
        }

        private async Task InitializeAsync()
        {
            InMemoryChatStore chatStore = new(_time, _identity);
            InMemoryOmnichannelStore omniStore = new();
            InMemoryRoutingStore routing = new(omniStore, _time);
            RecordingOmnichannelRealtimeNotifier notifier = new();
            await this.SeedMemberAsync(s_organization, s_caller).ConfigureAwait(false);
            await this.SeedMemberAsync(s_organization, s_a).ConfigureAwait(false);
            await this.SeedMemberAsync(s_organization, s_b).ConfigureAwait(false);

            omniStore.SeedAccount(new ChannelAccountRecord
            {
                OrganizationId = s_organization,
                Id = s_account,
                Kind = ChannelKind.ZaloPersonal,
                DisplayName = "Shop",
                State = ChannelAccountState.Active,
                CreatedByMemberId = s_caller,
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            });
            omniStore.SeedConversation(
                new ConversationRecord
                {
                    OrganizationId = s_organization,
                    Id = s_conversation,
                    ChannelAccountId = s_account,
                    ContactId = Guid.CreateVersion7(),
                    ProviderThreadId = "thread-batch",
                    State = ConversationState.Open,
                    AssigneeMemberIds = [],
                    PreviousAssigneeMemberIds = [],
                    WaitingSince = _time.GetUtcNow(),
                    CreatedAt = _time.GetUtcNow(),
                    UpdatedAt = _time.GetUtcNow(),
                },
                "Khách");

            this.Chat = ChatTestServicesFactory.Create(chatStore, this.Directory, new MemberTargetValidationCharacterizationTests.RecordingRealtimePublisher(), _time);
            this.Routing = RoutingServiceComposer.Create(omniStore, routing, this.Directory, notifier, new NoPresence(), _time);
            this.Omni = OmnichannelServiceComposer.Create(omniStore, this.Directory, notifier, _time, routing);

            OpenRoomResult room = await this.Chat
                .CreateChannelAsync(ChatCtx(), new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "base" })
                .ConfigureAwait(false);
            Assert.Equal(OpStatus.Ok, room.Status);
            this.Room = room.RoomId;
            this.Directory.Reset();
        }

        private Task SeedMemberAsync(OrganizationId organization, MemberId member)
            => _identity.CreateProvisionedMemberAsync(
                organization,
                new MemberRecord
                {
                    OrganizationId = organization,
                    Id = member,
                    DisplayName = "Member",
                    EmailNormalized = $"{member.Value:N}@example.test",
                    PasswordHash = "unused",
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    CreatedAt = _time.GetUtcNow(),
                },
                [],
                new AuditLogEntry
                {
                    OrganizationId = organization,
                    Id = Guid.CreateVersion7(),
                    ActorMemberId = member,
                    TargetMemberId = member,
                    Action = AuditAction.MemberProvisioned,
                    CreatedAt = _time.GetUtcNow(),
                });
    }

    private sealed class NoPresence : IAgentPresence
    {
        public bool IsOnline(OrganizationId organizationId, MemberId memberId) => false;
    }
}
