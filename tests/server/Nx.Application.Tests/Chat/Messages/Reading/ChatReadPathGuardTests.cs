// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Messages;
using Nx.Application.Chat.Rooms;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>Pins that room sync, history, typing and read states share the guard: status mapping, fail-closed ordering and one lookup per call.</summary>
public sealed class ChatReadPathGuardTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly IRoomStore _rooms;
    private readonly IRoomAccessStore _access;
    private readonly RoomSyncService _sync;
    private readonly RoomPresenceService _presence;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private bool _organizationSeeded;

    public ChatReadPathGuardTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _rooms = Substitute.For<IRoomStore>();
        _access = RoomAccessSubstitute.Create(_identity);
        _ = _rooms.GetRoomAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.GetRoomAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<CancellationToken>(2)));
        _ = _rooms.GetRoomMemberAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.GetRoomMemberAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<MemberId>(2), call.ArgAt<CancellationToken>(3)));
        _ = _access.GetRoomWithMembershipAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.GetRoomWithMembershipAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<MemberId>(2), call.ArgAt<CancellationToken>(3)));
        _ = _rooms.ListRoomReadCursorsAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.ListRoomReadCursorsAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<CancellationToken>(2)));
        _sync = new RoomSyncService(_access, _chat, _identity, new NullRealtime(), _time, _chat);
        _presence = new RoomPresenceService(_rooms, _access, new NullNotifier());
    }

    public static TheoryData<int> Operations { get; } = [0, 1, 2, 3];

    [Fact]
    public async Task SyncRoom_Member_LoadsRoomAndMembershipExactlyOnce()
    {
        (RoomId room, MemberId caller) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);

        SyncRoomResult result = await _sync.SyncRoomAsync(this.Context(caller), room, 0, 10).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        await this.AssertSingleLookupAsync(room, caller).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetRoomHistory_Member_LoadsRoomAndMembershipExactlyOnce()
    {
        (RoomId room, MemberId caller) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);

        GetRoomHistoryResult result = await _sync.GetRoomHistoryAsync(this.Context(caller), room, 0, 10).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        await this.AssertSingleLookupAsync(room, caller).ConfigureAwait(true);
    }

    [Fact]
    public async Task SetTyping_Member_LoadsRoomAndMembershipExactlyOnce()
    {
        (RoomId room, MemberId caller) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);

        OpStatus status = await _presence.SetTypingAsync(this.Context(caller), room, true, null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        await this.AssertSingleLookupAsync(room, caller).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetRoomReadStates_Member_LoadsRoomAndMembershipExactlyOnce()
    {
        (RoomId room, MemberId caller) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);

        (OpStatus status, RoomReadStates _) = await _presence.GetRoomReadStatesAsync(this.Context(caller), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        await this.AssertSingleLookupAsync(room, caller).ConfigureAwait(true);
        _ = await _rooms.Received(1).ListRoomReadCursorsAsync(_organization, room, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task ReadPath_PrivateRoomNonMember_ReturnsNotFound(int operation)
    {
        (RoomId room, MemberId _) = await this.SeedRoomAsync(RoomKind.PrivateChannel).ConfigureAwait(true);
        MemberId outsider = this.SeedMember("Outsider");

        Assert.Equal(OpStatus.NotFound, await this.RunAsync(operation, this.Context(outsider), room).ConfigureAwait(true));
        await this.AssertSingleLookupAsync(room, outsider).ConfigureAwait(true);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task ReadPath_PublicRoomNonMember_ReturnsForbidden(int operation)
    {
        (RoomId room, MemberId _) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);
        MemberId outsider = this.SeedMember("Outsider");

        Assert.Equal(OpStatus.Forbidden, await this.RunAsync(operation, this.Context(outsider), room).ConfigureAwait(true));
        await this.AssertSingleLookupAsync(room, outsider).ConfigureAwait(true);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task ReadPath_UnknownRoom_ReturnsNotFound(int operation)
    {
        (RoomId _, MemberId caller) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);

        RoomId unknown = RoomId.NewVersion7();

        Assert.Equal(OpStatus.NotFound, await this.RunAsync(operation, this.Context(caller), unknown).ConfigureAwait(true));
        await this.AssertSingleLookupAsync(unknown, caller).ConfigureAwait(true);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task ReadPath_EmptyRoomId_ReturnsInvalid(int operation)
    {
        (RoomId _, MemberId caller) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await this.RunAsync(operation, this.Context(caller), default).ConfigureAwait(true));
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task ReadPath_InactiveCaller_ReturnsForbidden_AndNeverLoadsTheRoom(int operation)
    {
        (RoomId room, MemberId caller) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);
        MemberId inactive = this.SeedMember("Inactive", MemberStatus.Disabled);
        _ = caller;

        Assert.Equal(OpStatus.Forbidden, await this.RunAsync(operation, this.Context(inactive), room).ConfigureAwait(true));

        _ = await _access.DidNotReceive().GetRoomWithMembershipAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task ReadPath_EmptyContext_ReturnsUnauthorized(int operation)
    {
        (RoomId room, MemberId caller) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, await this.RunAsync(operation, this.Context(caller, OrganizationId.Empty), room).ConfigureAwait(true));
        Assert.Equal(OpStatus.Unauthorized, await this.RunAsync(operation, this.Context(MemberId.Empty), room).ConfigureAwait(true));
        _ = await _access.DidNotReceive().GetRoomWithMembershipAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SyncRooms_EmptyContext_ReturnsUnauthorized()
    {
        (RoomId _, MemberId caller) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, (await _sync.SyncRoomsAsync(this.Context(caller, OrganizationId.Empty)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await _sync.SyncRoomsAsync(this.Context(MemberId.Empty)).ConfigureAwait(true)).Status);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task ReadPath_CrossOrganizationRoom_ReturnsNotFound(int operation)
    {
        (RoomId room, MemberId _) = await this.SeedRoomAsync(RoomKind.PublicChannel).ConfigureAwait(true);
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId otherMember = this.SeedMember("Other", MemberStatus.Active, other);

        Assert.Equal(OpStatus.NotFound, await this.RunAsync(operation, this.Context(otherMember, other), room).ConfigureAwait(true));

        _ = await _access.DidNotReceive().GetRoomWithMembershipAsync(_organization, Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().ListRoomReadCursorsAsync(_organization, Arg.Any<RoomId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private async Task AssertSingleLookupAsync(RoomId room, MemberId caller)
    {
        _ = await _access.Received(1).GetRoomWithMembershipAsync(_organization, room, caller, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomMemberAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private async Task<OpStatus> RunAsync(int operation, RequestContext context, RoomId room)
        => operation switch
        {
            0 => (await _sync.SyncRoomAsync(context, room, 0, 10).ConfigureAwait(true)).Status,
            1 => (await _sync.GetRoomHistoryAsync(context, room, 0, 10).ConfigureAwait(true)).Status,
            2 => await _presence.SetTypingAsync(context, room, true, null).ConfigureAwait(true),
            _ => (await _presence.GetRoomReadStatesAsync(context, room).ConfigureAwait(true)).Status,
        };

    private async Task<(RoomId Room, MemberId Caller)> SeedRoomAsync(RoomKind kind)
    {
        DateTimeOffset now = _time.GetUtcNow();
        RoomId room = RoomId.NewVersion7();
        MemberId owner = this.SeedMember("Owner");
        MemberId peer = this.SeedMember("Peer");
        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = room,
                Kind = kind,
                Name = "room",
                CreatedBy = owner,
                CreatedAt = now,
                MemberCount = 2,
            },
            [
                new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = owner, Role = RoomMemberRole.Owner, JoinedAt = now },
                new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = peer, Role = RoomMemberRole.Member, JoinedAt = now },
            ]);
        await Task.CompletedTask.ConfigureAwait(true);
        return (room, owner);
    }

    private MemberId SeedMember(string displayName, MemberStatus status = MemberStatus.Active, OrganizationId? organization = null)
    {
        OrganizationId tenant = organization ?? _organization;
        MemberId memberId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        bool seeded = tenant == _organization && _organizationSeeded;
        if (!seeded)
        {
            _identity.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = tenant,
                Slug = $"slug-{tenant.Value:N}",
                Name = "Test Organization",
                Status = OrganizationStatus.Active,
                CreatedAt = now,
                ChatReceiptsEnabled = true,
            }).GetAwaiter().GetResult();
            _identity.EnsureSystemRolesSeededAsync(tenant, SystemRoleCatalog.CreateSystemRoles(tenant, now)).GetAwaiter().GetResult();
            if (tenant == _organization)
            {
                _organizationSeeded = true;
            }
        }

        IReadOnlyList<OrganizationRoleDefinition> roles = _identity.ListOrganizationRolesAsync(tenant).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            tenant,
            new MemberRecord
            {
                OrganizationId = tenant,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = status,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = tenant,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
        return memberId;
    }

    private RequestContext Context(MemberId memberId, OrganizationId? organization = null)
        => this.Context(organization ?? _organization, memberId);

    private RequestContext Context(OrganizationId organization, MemberId memberId)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1UL,
            CancellationToken.None);
    }

    private sealed class NullNotifier : IRoomPresenceNotifier
    {
        public Task PublishTypingAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, bool isTyping, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishReadReceiptAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long lastReadSeq, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NullRealtime : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludedConnectionKey, CancellationToken ct = default) => Task.CompletedTask;

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
    }
}
