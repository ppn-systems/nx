// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Conversations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Reading the participants of a group conversation: gate, tenancy, visibility, kind and the derived list.</summary>
public sealed class GroupParticipantsServiceTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
    private static readonly MemberId s_agentA = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
    private static readonly MemberId s_agentB = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));
    private static readonly MemberId s_stranger = new(Guid.Parse("01930000-0000-7000-8000-00000000a1ff"));
    private static readonly Guid s_accountA = Guid.Parse("01930000-0000-7000-8000-00000000a201");
    private static readonly Guid s_accountB = Guid.Parse("01930000-0000-7000-8000-00000000b201");
    private static readonly Guid s_groupA = Guid.Parse("01930000-0000-7000-8000-00000000a301");
    private static readonly Guid s_groupB = Guid.Parse("01930000-0000-7000-8000-00000000b301");
    private static readonly Guid s_direct = Guid.Parse("01930000-0000-7000-8000-00000000a302");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly InMemoryRoutingStore _routing;

    public GroupParticipantsServiceTests() => _routing = new InMemoryRoutingStore(_store, _time);

    [Fact]
    public async Task Gate_WithoutReadPermission_IsForbidden_AndTheStoreIsNotCalled()
    {
        await this.SeedAsync().ConfigureAwait(true);
        CountingStore counting = new(new InMemoryGroupParticipantStore(_store));
        ConversationSyncService sync = new(_store, _store, counting, new CallerAccessGuard(_identity, _store, _routing));

        GroupParticipantsResult result = await sync.GetGroupParticipantsAsync(Context(s_organizationA, s_agentA), s_groupA).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(result.Participants);
        Assert.Equal(0, counting.Calls);
    }

    [Fact]
    public async Task Gate_InactiveCaller_IsUnauthorized()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);

        GroupParticipantsResult result = await service
            .GetGroupParticipantsAsync(Context(s_organizationA, s_stranger, Permissions.OmnichannelConversationRead), s_groupA)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, result.Status);
        Assert.Empty(result.Participants);
    }

    [Fact]
    public async Task EmptyConversationId_IsInvalid()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task UnknownConversation_IsNotFound()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(result.Participants);
    }

    [Fact]
    public async Task ConversationOfAnotherOrganization_IsNotFound_AndEqualToUnknown()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        this.Say(s_organizationA, s_groupA, "uid-a", "Tên của A", 1);
        this.Say(s_organizationB, s_groupB, "uid-b", "Tên của B", 1);

        GroupParticipantsResult foreign = await service
            .GetGroupParticipantsAsync(Context(s_organizationB, s_agentB, Permissions.OmnichannelConversationRead), s_groupA)
            .ConfigureAwait(true);
        GroupParticipantsResult unknown = await service
            .GetGroupParticipantsAsync(Context(s_organizationB, s_agentB, Permissions.OmnichannelConversationRead), Guid.CreateVersion7())
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, foreign.Status);
        Assert.Equal(unknown.Status, foreign.Status);
        Assert.Equal(unknown.GroupMemberCount, foreign.GroupMemberCount);
        Assert.Equal(unknown.Truncated, foreign.Truncated);
        Assert.Empty(foreign.Participants);
    }

    [Fact]
    public async Task DirectConversation_IsInvalid()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), s_direct).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(result.Participants);
    }

    [Fact]
    public async Task InvisibleConversation_ForACallerWithoutAssign_IsNotFound()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        this.Say(s_organizationA, s_groupA, "uid-1", "Lan", 1);
        _ = await _routing
            .SaveSettingsAsync(
                s_organizationA,
                new RoutingSettings { ChannelAccountId = s_accountA, Visibility = VisibilityMode.AssignedOnly },
                [],
                false,
                s_agentA)
            .ConfigureAwait(true);

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), s_groupA).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(result.Participants);
    }

    [Fact]
    public async Task Group_ListsDistinctSendersWithLatestName_NewestFirst()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        this.Say(s_organizationA, s_groupA, "uid-1", "Lan", 1);
        this.Say(s_organizationA, s_groupA, "uid-2", "Minh", 2);
        this.Say(s_organizationA, s_groupA, "uid-1", "Lan", 3);

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), s_groupA).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(["uid-1", "uid-2"], [.. result.Participants.Select(static p => p.ProviderUserId)]);
        Assert.Equal(At(3), result.Participants[0].LastMessageAt);
    }

    [Fact]
    public async Task RenamedSender_AppearsOnceWithTheNewName()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        this.Say(s_organizationA, s_groupA, "uid-1", "Lan", 1);
        this.Say(s_organizationA, s_groupA, "uid-1", "Lan Anh", 2);
        this.Say(s_organizationA, s_groupA, "uid-2", "Minh", 3);

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), s_groupA).ConfigureAwait(true);

        Assert.Equal(2, result.Participants.Count);
        Assert.Equal("Lan Anh", result.Participants.Single(static p => p.ProviderUserId == "uid-1").DisplayName);
    }

    [Fact]
    public async Task OwnEchoAndOutboundAndNotes_AreNotListed()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        this.Say(s_organizationA, s_groupA, "uid-1", "Lan", 1);
        _ = _store.SeedMessage(Message(s_organizationA, s_groupA, "uid-self", string.Empty, 2, MessageDirection.Inbound));
        _ = _store.SeedMessage(Message(s_organizationA, s_groupA, "uid-out", "Nhân viên", 3, MessageDirection.Outbound));
        _ = _store.SeedMessage(Message(s_organizationA, s_groupA, string.Empty, "Không id", 4, MessageDirection.Inbound));

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), s_groupA).ConfigureAwait(true);

        Assert.Equal(["uid-1"], [.. result.Participants.Select(static p => p.ProviderUserId)]);
    }

    [Fact]
    public async Task AnonymisedSender_IsNotListed()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        this.Say(s_organizationA, s_groupA, "uid-1", "Lan", 1);
        _ = _store.SeedMessage(Message(s_organizationA, s_groupA, "erased-sender:0123456789abcdef", string.Empty, 2, MessageDirection.Inbound));

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), s_groupA).ConfigureAwait(true);

        Assert.Equal(["uid-1"], [.. result.Participants.Select(static p => p.ProviderUserId)]);
    }

    [Fact]
    public async Task MoreThanMaxListed_IsTruncatedAndFlagged()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        for (int i = 0; i < GroupParticipant.MaxListed + 1; i++)
        {
            this.Say(s_organizationA, s_groupA, "uid-" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture), "Người " + i, i + 1);
        }

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), s_groupA).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.True(result.Truncated);
        Assert.Equal(GroupParticipant.MaxListed, result.Participants.Count);
    }

    [Fact]
    public async Task ExactlyMaxListed_IsNotTruncated()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        for (int i = 0; i < GroupParticipant.MaxListed; i++)
        {
            this.Say(s_organizationA, s_groupA, "uid-" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture), "Người " + i, i + 1);
        }

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), s_groupA).ConfigureAwait(true);

        Assert.False(result.Truncated);
        Assert.Equal(GroupParticipant.MaxListed, result.Participants.Count);
    }

    [Fact]
    public async Task Reply_CarriesTheConversationsGroupMemberCount()
    {
        OmnichannelService service = await this.CreateAsync().ConfigureAwait(true);
        this.Say(s_organizationA, s_groupA, "uid-1", "Lan", 1);

        GroupParticipantsResult result = await service.GetGroupParticipantsAsync(Reader(), s_groupA).ConfigureAwait(true);

        Assert.Equal(42, result.GroupMemberCount);
        Assert.Equal(s_groupA, result.ConversationId);
    }

    private static RequestContext Reader()
        => Context(s_organizationA, s_agentA, Permissions.OmnichannelConversationRead);

    private static DateTimeOffset At(int minute) => new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero).AddSeconds(minute);

    private static ChannelMessageRecord Message(OrganizationId organization, Guid conversationId, string senderId, string senderName, int second, MessageDirection direction)
        => new()
        {
            OrganizationId = organization,
            ConversationId = conversationId,
            Id = Guid.CreateVersion7(),
            Direction = direction,
            Body = "nội dung",
            DeliveryState = direction == MessageDirection.Outbound ? DeliveryState.Sent : DeliveryState.None,
            CreatedAt = At(second),
            SenderProviderUserId = senderId,
            SenderDisplayName = senderName,
        };

    private static RequestContext Context(OrganizationId organization, MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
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

    private void Say(OrganizationId organization, Guid conversationId, string senderId, string senderName, int second)
        => _ = _store.SeedMessage(Message(organization, conversationId, senderId, senderName, second, MessageDirection.Inbound));

    private async Task<OmnichannelService> CreateAsync()
    {
        await this.SeedAsync().ConfigureAwait(false);
        return OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, _routing);
    }

    private async Task SeedAsync()
    {
        await this.SeedMemberAsync(s_organizationA, s_agentA).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationB, s_agentB).ConfigureAwait(false);
        this.SeedAccount(s_organizationA, s_accountA);
        this.SeedAccount(s_organizationB, s_accountB);
        _store.SeedConversation(this.Conversation(s_organizationA, s_groupA, s_accountA, ChannelConversationKind.Group, 42), "Nhóm A");
        _store.SeedConversation(this.Conversation(s_organizationA, s_direct, s_accountA, ChannelConversationKind.Direct, 0), "Khách");
        _store.SeedConversation(this.Conversation(s_organizationB, s_groupB, s_accountB, ChannelConversationKind.Group, 7), "Nhóm B");
    }

    private ConversationRecord Conversation(OrganizationId organization, Guid id, Guid account, ChannelConversationKind kind, int memberCount)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            ChannelAccountId = account,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + id.ToString("N"),
            State = ConversationState.Open,
            AssigneeMemberIds = [],
            Kind = kind,
            GroupMemberCount = memberCount,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

    private void SeedAccount(OrganizationId organization, Guid id)
        => _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = id,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = organization == s_organizationA ? s_agentA : s_agentB,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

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

    private sealed class CountingStore : IGroupParticipantStore
    {
        private readonly IGroupParticipantStore _inner;

        public CountingStore(IGroupParticipantStore inner) => _inner = inner;

        public int Calls { get; private set; }

        public Task<IReadOnlyList<GroupParticipant>> ListAsync(OrganizationId organizationId, Guid conversationId, int limit, CancellationToken ct = default)
        {
            this.Calls++;
            return _inner.ListAsync(organizationId, conversationId, limit, ct);
        }

        public Task<IReadOnlyList<string>> FilterKnownSendersAsync(OrganizationId organizationId, Guid conversationId, IReadOnlyList<string> providerUserIds, CancellationToken ct)
            => _inner.FilterKnownSendersAsync(organizationId, conversationId, providerUserIds, ct);
    }
}
