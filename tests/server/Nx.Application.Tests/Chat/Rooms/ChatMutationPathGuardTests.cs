// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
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

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>Pins that join, add members, leave, send and respond room invitation share the guard: status mapping, fail-closed ordering and lookup counts.</summary>
public sealed class ChatMutationPathGuardTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly IRoomStore _rooms;
    private readonly IRoomAccessStore _access;
    private readonly RoomMembershipService _membership;
    private readonly RoomInvitationService _invitations;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private bool _organizationSeeded;

    public ChatMutationPathGuardTests()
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
        _ = _rooms.JoinPublicChannelAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.JoinPublicChannelAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<MemberId>(2), call.ArgAt<DateTimeOffset>(3), call.ArgAt<CancellationToken>(4)));
        _ = _rooms.AddRoomMembersAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<IReadOnlyList<MemberId>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.AddRoomMembersAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<IReadOnlyList<MemberId>>(2), call.ArgAt<DateTimeOffset>(3), call.ArgAt<CancellationToken>(4)));
        _ = _rooms.LeaveRoomAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.LeaveRoomAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<MemberId>(2), call.ArgAt<CancellationToken>(3)));
        NullRealtime realtime = new();
        _membership = new RoomMembershipService(_rooms, _access, _identity, realtime, realtime, _time);
        _invitations = new RoomInvitationService(_chat, _rooms, _access, _identity, realtime, realtime, _time);
    }

    // 0 = Join, 1 = Add, 2 = Leave, 3 = SendInvitation, 4 = RespondInvitation
    public static TheoryData<int> AllOperations { get; } = [0, 1, 2, 3, 4];

    public static TheoryData<int> RoomOperations { get; } = [0, 1, 2, 3];

    public static TheoryData<int> NonJoinRoomOperations { get; } = [1, 2, 3];

    [Fact]
    public async Task Leave_Member_LoadsRoomAndMembershipExactlyOnce()
    {
        (RoomId room, MemberId owner, MemberId peer) = this.SeedRoom(RoomKind.PublicChannel);
        _ = owner;

        OpStatus status = await this.RunAsync(2, this.Context(peer), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        await this.AssertSingleLookupAsync(room, peer).ConfigureAwait(true);
    }

    [Fact]
    public async Task AddMembers_RoomOwner_LoadsRoomAndCallerMembershipExactlyOnce()
    {
        (RoomId room, MemberId owner, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);

        OpStatus status = await this.RunAsync(1, this.Context(owner), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        await this.AssertSingleLookupAsync(room, owner).ConfigureAwait(true);
    }

    [Fact]
    public async Task SendInvitation_RoomOwner_LoadsRoomAndCallerMembershipExactlyOnce()
    {
        (RoomId room, MemberId owner, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);

        OpStatus status = await this.RunAsync(3, this.Context(owner), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        await this.AssertSingleLookupAsync(room, owner).ConfigureAwait(true);
    }

    [Fact]
    public async Task JoinPublicChannel_Caller_LoadsRoomOnce_AndNeverReadsMembership()
    {
        (RoomId room, MemberId _, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        MemberId outsider = this.SeedMember("Outsider");

        OpStatus status = await this.RunAsync(0, this.Context(outsider), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await _rooms.Received(1).GetRoomAsync(_organization, room, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomMemberAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [MemberData(nameof(NonJoinRoomOperations))]
    public async Task Mutation_PrivateRoomNonMember_ReturnsNotFound(int operation)
    {
        (RoomId room, MemberId _, MemberId _) = this.SeedRoom(RoomKind.PrivateChannel);
        MemberId outsider = this.SeedMember("Outsider");

        Assert.Equal(OpStatus.NotFound, await this.RunAsync(operation, this.Context(outsider), room).ConfigureAwait(true));
    }

    public static TheoryData<OrganizationRole, int> OrganizationAdminOperations { get; } = new()
    {
        { OrganizationRole.Admin, 1 },
        { OrganizationRole.Admin, 3 },
        { OrganizationRole.Owner, 1 },
        { OrganizationRole.Owner, 3 },
    };

    [Theory]
    [MemberData(nameof(OrganizationAdminOperations))]
    public async Task Mutation_OrganizationAdminNotInPublicRoom_Succeeds(OrganizationRole role, int operation)
    {
        (RoomId room, MemberId _, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        MemberId admin = this.SeedMember("Admin");
        RequestContext context = this.Context(_organization, admin, role);

        Assert.Equal(OpStatus.Ok, await this.RunAsync(operation, context, room).ConfigureAwait(true));

        _ = await _access.Received(1).GetRoomWithMembershipAsync(_organization, room, admin, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomMemberAsync(_organization, room, admin, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Mutation_PlainRoomMember_ReturnsForbidden(int operation)
    {
        (RoomId room, MemberId _, MemberId peer) = this.SeedRoom(RoomKind.PublicChannel);

        Assert.Equal(OpStatus.Forbidden, await this.RunAsync(operation, this.Context(peer), room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Leave_PublicRoomNonMember_ReturnsForbidden()
    {
        (RoomId room, MemberId _, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        MemberId outsider = this.SeedMember("Outsider");

        Assert.Equal(OpStatus.Forbidden, await this.RunAsync(2, this.Context(outsider), room).ConfigureAwait(true));
    }

    [Theory]
    [MemberData(nameof(RoomOperations))]
    public async Task Mutation_UnknownRoom_ReturnsNotFound(int operation)
    {
        (RoomId _, MemberId owner, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);

        Assert.Equal(OpStatus.NotFound, await this.RunAsync(operation, this.Context(owner), RoomId.NewVersion7()).ConfigureAwait(true));
    }

    [Theory]
    [MemberData(nameof(AllOperations))]
    public async Task Mutation_InactiveCaller_ReturnsForbidden_AndNeverLoadsTheRoom(int operation)
    {
        (RoomId room, MemberId _, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        MemberId inactive = this.SeedMember("Inactive", MemberStatus.Disabled);

        Assert.Equal(OpStatus.Forbidden, await this.RunAsync(operation, this.Context(inactive), room).ConfigureAwait(true));

        _ = await _access.DidNotReceive().GetRoomWithMembershipAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [MemberData(nameof(AllOperations))]
    public async Task Mutation_EmptyContext_ReturnsUnauthorized(int operation)
    {
        (RoomId room, MemberId owner, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);

        Assert.Equal(OpStatus.Unauthorized, await this.RunAsync(operation, this.Context(owner, OrganizationId.Empty), room).ConfigureAwait(true));
        Assert.Equal(OpStatus.Unauthorized, await this.RunAsync(operation, this.Context(MemberId.Empty), room).ConfigureAwait(true));
        _ = await _access.DidNotReceive().GetRoomWithMembershipAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [MemberData(nameof(RoomOperations))]
    public async Task Mutation_CrossOrganizationRoom_ReturnsNotFound(int operation)
    {
        (RoomId room, MemberId _, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId otherMember = this.SeedMember("Other", MemberStatus.Active, other);

        Assert.Equal(OpStatus.NotFound, await this.RunAsync(operation, this.Context(other, otherMember), room).ConfigureAwait(true));

        _ = await _access.DidNotReceive().GetRoomWithMembershipAsync(_organization, Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private async Task AssertSingleLookupAsync(RoomId room, MemberId caller)
    {
        _ = await _access.Received(1).GetRoomWithMembershipAsync(_organization, room, caller, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _rooms.DidNotReceive().GetRoomMemberAsync(_organization, room, caller, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private async Task<OpStatus> RunAsync(int operation, RequestContext context, RoomId room)
    {
        MemberId target = this.SeedMember("Target");
        return operation switch
        {
            0 => await _membership.JoinPublicChannelAsync(context, room).ConfigureAwait(true),
            1 => await _membership.AddRoomMembersAsync(context, room, [target]).ConfigureAwait(true),
            2 => await _membership.LeaveRoomAsync(context, room).ConfigureAwait(true),
            3 => await _invitations.SendRoomInvitationAsync(context, room, target).ConfigureAwait(true),
            _ => await _invitations.RespondRoomInvitationAsync(context, RoomInvitationId.NewVersion7(), true).ConfigureAwait(true),
        };
    }

    private (RoomId Room, MemberId Owner, MemberId Peer) SeedRoom(RoomKind kind)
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
        return (room, owner, peer);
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

    private RequestContext Context(OrganizationId organization, MemberId memberId, OrganizationRole role = OrganizationRole.Member)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1UL,
            CancellationToken.None);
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
