// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Rooms;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Common;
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

/// <summary>Who may administer which room, and what each change does to the people in it.</summary>
public sealed class RoomAdministrationServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly IConnectionGroupMembership _groups = Substitute.For<IConnectionGroupMembership>();
    private readonly IChatRealtimeNotifier _notifier = Substitute.For<IChatRealtimeNotifier>();
    private readonly RoomAdministrationService _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _admin;
    private readonly MemberId _owner;
    private readonly MemberId _member;
    private readonly MemberId _outsider;

    public RoomAdministrationServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _ = _groups.WatchMemberRooms(default, default).ReturnsForAnyArgs(NoRoomGroupWatch.Instance);
        _service = new RoomAdministrationService(_chat, _chat, _identity, _groups, _notifier, _time);
        _admin = this.SeedMember(_organization, "Admin");
        _owner = this.SeedMember(_organization, "Owner");
        _member = this.SeedMember(_organization, "Member");
        _outsider = this.SeedMember(_organization, "Outsider");
    }

    /// <summary>Every action, each against a room it would be allowed to change.</summary>
    public static TheoryData<string> Actions => ["list", "members", "appoint", "demote", "add", "remove", "close", "reopen"];

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task AdministratorOutsideTheRoom_MayDoEveryAction(string action)
    {
        RoomId room = this.SeedRoom(RoomKind.PrivateChannel, closed: action == "reopen");

        Assert.Equal(OpStatus.Ok, await this.RunAsync(action, this.Administrator(), room).ConfigureAwait(true));
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task MemberWithoutThePermission_IsRefused(string action)
    {
        RoomId room = this.SeedRoom(RoomKind.PrivateChannel, closed: action == "reopen");

        // The room's own owner: owning a room is not administering rooms.
        Assert.Equal(OpStatus.Forbidden, await this.RunAsync(action, this.Context(_organization, _owner), room).ConfigureAwait(true));
        this.AssertUnchanged(room, closed: action == "reopen");
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task CustomRoleWithAWildcard_IsRefused(string action)
    {
        RoomId room = this.SeedRoom(RoomKind.PrivateChannel, closed: action == "reopen");

        foreach (string wildcard in (string[])["*", "chat.*", "chat.room.*"])
        {
            Assert.Equal(OpStatus.Forbidden, await this.RunAsync(action, this.Context(_organization, _outsider, wildcard), room).ConfigureAwait(true));
        }

        this.AssertUnchanged(room, closed: action == "reopen");
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task AdministratorOfAnotherOrganization_SeesAndChangesNothing(string action)
    {
        RoomId room = this.SeedRoom(RoomKind.PrivateChannel, closed: action == "reopen");
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId stranger = this.SeedMember(other, "Stranger");
        RequestContext context = this.Context(other, stranger, Permissions.ChatRoomAdminister);

        if (action == "list")
        {
            (OpStatus status, IReadOnlyList<AdministeredRoomRecord> rooms, _, _) = await this.ListAsync(context).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, status);
            Assert.Empty(rooms);
            return;
        }

        OpStatus refused = await this.RunAsync(action, context, room).ConfigureAwait(true);

        // A member id of the first organization is unknown in the second one.
        Assert.Contains(refused, (OpStatus[])[OpStatus.NotFound, OpStatus.Invalid]);
        this.AssertUnchanged(room, closed: action == "reopen");
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task DirectMessages_AreNotFound(string action)
    {
        RoomId direct = this.SeedRoom(RoomKind.Direct);

        if (action == "list")
        {
            (_, IReadOnlyList<AdministeredRoomRecord> rooms, _, _) = await this.ListAsync(this.Administrator()).ConfigureAwait(true);
            Assert.Empty(rooms);
            return;
        }

        Assert.Equal(OpStatus.NotFound, await this.RunAsync(action, this.Administrator(), direct).ConfigureAwait(true));
        this.AssertUnchanged(direct);
    }

    [Theory]
    [InlineData("list", OpStatus.Ok)]
    [InlineData("members", OpStatus.Ok)]
    [InlineData("appoint", OpStatus.Forbidden)]
    [InlineData("demote", OpStatus.Forbidden)]
    [InlineData("add", OpStatus.Forbidden)]
    [InlineData("remove", OpStatus.Forbidden)]
    [InlineData("close", OpStatus.Forbidden)]
    [InlineData("reopen", OpStatus.Forbidden)]
    public async Task AutomaticGroup_CanBeReadButNotChanged(string action, OpStatus expected)
    {
        RoomId room = this.SeedRoom(RoomKind.PrivateChannel, managed: true);

        Assert.Equal(expected, await this.RunAsync(action, this.Administrator(), room).ConfigureAwait(true));
        this.AssertUnchanged(room);
    }

    [Theory]
    [InlineData("appoint", OpStatus.Ok)]
    [InlineData("demote", OpStatus.Ok)]
    [InlineData("add", OpStatus.Forbidden)]
    [InlineData("remove", OpStatus.Ok)]
    [InlineData("close", OpStatus.Ok)]
    [InlineData("reopen", OpStatus.Ok)]
    public async Task ClosedRoom_TakesNoNewMembers(string action, OpStatus expected)
    {
        RoomId room = this.SeedRoom(RoomKind.PrivateChannel, closed: true);

        Assert.Equal(expected, await this.RunAsync(action, this.Administrator(), room).ConfigureAwait(true));
    }

    [Fact]
    public async Task Administrator_CanNeitherAddNorAppointThemselvesFromOutside()
    {
        RoomId room = this.SeedRoom(RoomKind.PrivateChannel);
        RequestContext admin = this.Administrator();

        Assert.Equal(OpStatus.Forbidden, await _service.AddMembersAsync(admin, room, [_admin]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _service.AddMembersAsync(admin, room, [_outsider, _admin]).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await _service.SetRoleAsync(admin, room, _admin, RoomMemberRole.Owner).ConfigureAwait(true));

        this.AssertUnchanged(room);
    }

    [Fact]
    public async Task AddedToAPrivateRoom_SeesFromNowOn_WhateverTheRoomSetting()
    {
        RoomId privateRoom = this.SeedRoom(RoomKind.PrivateChannel, history: 5);
        RoomId publicRoom = this.SeedRoom(RoomKind.PublicChannel, history: 5);

        _ = await _service.AddMembersAsync(this.Administrator(), privateRoom, [_outsider]).ConfigureAwait(true);
        _ = await _service.AddMembersAsync(this.Administrator(), publicRoom, [_outsider]).ConfigureAwait(true);

        Assert.Equal(5, (await _chat.GetRoomMemberAsync(_organization, privateRoom, _outsider).ConfigureAwait(true))!.ClearedBeforeSeq);
        Assert.Equal(0, (await _chat.GetRoomMemberAsync(_organization, publicRoom, _outsider).ConfigureAwait(true))!.ClearedBeforeSeq);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LastOwnerRemovedOrDemoted_ShowsUpWithoutAnOwner(bool remove)
    {
        RoomId room = this.SeedRoom(RoomKind.PublicChannel);
        RequestContext admin = this.Administrator();
        (_, IReadOnlyList<AdministeredRoomRecord> before, _, _) = await this.ListAsync(admin, AdministeredRoomFilter.WithoutOwner).ConfigureAwait(true);
        Assert.Empty(before);

        OpStatus status = remove
            ? await _service.RemoveMemberAsync(admin, room, _owner).ConfigureAwait(true)
            : await _service.SetRoleAsync(admin, room, _owner, RoomMemberRole.Member).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        (_, IReadOnlyList<AdministeredRoomRecord> after, _, _) = await this.ListAsync(admin, AdministeredRoomFilter.WithoutOwner).ConfigureAwait(true);
        Assert.Equal(room, Assert.Single(after).RoomId);
    }

    [Fact]
    public async Task EveryMemberHearsOfAChange_AndTheRoomSaysAnAdministratorMadeIt()
    {
        RoomId room = this.SeedRoom(RoomKind.PrivateChannel);

        _ = await _service.AddMembersAsync(this.Administrator(), room, [_outsider]).ConfigureAwait(true);

        _ = _groups.ReceivedWithAnyArgs(1).WatchMemberRooms(default, default);
        await _notifier.Received(1).PublishRoomMessageCreatedAsync(
            _organization,
            Arg.Is<MessageRecord>(m => m.Kind == MessageKind.System && m.Body == RoomSystemEventCodes.AdministratorAddedMembers && m.SenderId == _admin),
            null,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        foreach (MemberId memberId in (MemberId[])[_owner, _member, _outsider])
        {
            await _notifier.Received(1).PublishRoomListChangedAsync(
                _organization, memberId, room, RoomListChangeKind.MetadataUpdated, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }

        await _notifier.Received(1).PublishRoomListChangedAsync(
            _organization, _outsider, room, RoomListChangeKind.Joined, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ClosedRoom_RefusesPostsUntilItIsReopened()
    {
        RoomId room = this.SeedRoom(RoomKind.PublicChannel);
        ChatTestServices chat = ChatTestServicesFactory.Create(_chat, _identity, Substitute.For<IRealtimePublisher>(), _time);
        RequestContext member = this.Context(_organization, _member);

        Assert.Equal(OpStatus.Ok, (await chat.SendMessageAsync(member, Hello(room)).ConfigureAwait(true)).Status);

        _ = await _service.SetClosedAsync(this.Administrator(), room, true).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, (await chat.SendMessageAsync(member, Hello(room)).ConfigureAwait(true)).Status);

        _ = await _service.SetClosedAsync(this.Administrator(), room, false).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await chat.SendMessageAsync(member, Hello(room)).ConfigureAwait(true)).Status);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task NobodyMayPostInAClosedRoom_NotEvenItsOwner(bool closed, bool expected)
    {
        RoomId room = this.SeedRoom(RoomKind.PublicChannel, closed: closed);

        Assert.Equal(expected, RoomAuthorizer.CanPostMessage(
            this.Context(_organization, _owner).Permissions,
            (await _chat.GetRoomAsync(_organization, room).ConfigureAwait(true))!,
            await _chat.GetRoomMemberAsync(_organization, room, _owner).ConfigureAwait(true)));
    }

    [Fact]
    public async Task MemberSearch_IsTrimmed_AndReachesTheStore()
    {
        RoomId room = this.SeedRoom(RoomKind.PublicChannel);

        (OpStatus status, IReadOnlyList<RoomMemberSummaryRecord> members, _, _) = await _service
            .ListMembersAsync(this.Administrator(), room, "  own ", MemberId.Empty, default, 50).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal([_owner], members.Select(static m => m.MemberId));
    }

    [Theory]
    [InlineData((byte)0, OpStatus.Invalid)]
    [InlineData((byte)4, OpStatus.Invalid)]
    [InlineData((byte)RoomMemberRole.Member, OpStatus.Ok)]
    [InlineData((byte)RoomMemberRole.Moderator, OpStatus.Ok)]
    [InlineData((byte)RoomMemberRole.Owner, OpStatus.Ok)]
    public async Task MemberPageAfterARow_NeedsThatRowsRole(byte role, OpStatus expected)
    {
        RoomId room = this.SeedRoom(RoomKind.PublicChannel);

        (OpStatus status, _, _, _) = await _service
            .ListMembersAsync(this.Administrator(), room, string.Empty, _member, (RoomMemberRole)role, 50).ConfigureAwait(true);

        Assert.Equal(expected, status);
    }

    [Fact]
    public async Task APageWithACursor_OrBehindTheRowCap_IsRefused_AndAPagePastTheEndIsEmpty()
    {
        RequestContext admin = this.Administrator();

        async Task<OpStatus> RoomsAsync(int page, int limit, RoomId after = default)
            => (await _service.ListRoomsAsync(admin, string.Empty, AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, after, limit, page).ConfigureAwait(false)).Status;

        Assert.Equal(OpStatus.Ok, await RoomsAsync(100, 100).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RoomsAsync(101, 100).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RoomsAsync(-1, 10).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RoomsAsync(1, 10, RoomId.NewVersion7()).ConfigureAwait(true));
        (OpStatus status, IReadOnlyList<RoomMemberSummaryRecord> members, _, _) = await _service
            .ListMembersAsync(admin, RoomId.NewVersion7(), string.Empty, MemberId.NewVersion7(), default, 10, page: 1)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(members);
    }

    private static SendMessageCommand Hello(RoomId room) => new() { RoomId = room, ClientMessageId = Guid.CreateVersion7(), Body = "hello" };

    private RequestContext Administrator() => this.Context(_organization, _admin, Permissions.ChatRoomAdminister);

    private Task<(OpStatus Status, IReadOnlyList<AdministeredRoomRecord> Rooms, bool HasMore, PageTotal Total)> ListAsync(
        RequestContext context,
        AdministeredRoomFilter filter = AdministeredRoomFilter.None)
        => _service.ListRoomsAsync(context, string.Empty, AdministeredRoomKindFilter.Any, filter, RoomId.Empty, 50);

    private async Task<OpStatus> RunAsync(string action, RequestContext context, RoomId room) => action switch
    {
        "list" => (await this.ListAsync(context).ConfigureAwait(false)).Status,
        "members" => (await _service.ListMembersAsync(context, room, string.Empty, MemberId.Empty, default, 50).ConfigureAwait(false)).Status,
        "appoint" => await _service.SetRoleAsync(context, room, _member, RoomMemberRole.Owner).ConfigureAwait(false),
        "demote" => await _service.SetRoleAsync(context, room, _owner, RoomMemberRole.Member).ConfigureAwait(false),
        "add" => await _service.AddMembersAsync(context, room, [_outsider]).ConfigureAwait(false),
        "remove" => await _service.RemoveMemberAsync(context, room, _member).ConfigureAwait(false),
        "close" => await _service.SetClosedAsync(context, room, true).ConfigureAwait(false),
        "reopen" => await _service.SetClosedAsync(context, room, false).ConfigureAwait(false),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    private void AssertUnchanged(RoomId room, bool closed = false)
    {
        RoomRecord record = _chat.GetRoomAsync(_organization, room).GetAwaiter().GetResult()!;
        Assert.Equal(closed, record.ClosedAt is not null);
        Assert.Equal(2, record.MemberCount);
        Assert.Equal(RoomMemberRole.Owner, _chat.GetRoomMemberAsync(_organization, room, _owner).GetAwaiter().GetResult()!.Role);
        Assert.Equal(RoomMemberRole.Member, _chat.GetRoomMemberAsync(_organization, room, _member).GetAwaiter().GetResult()!.Role);
        Assert.Null(_chat.GetRoomMemberAsync(_organization, room, _outsider).GetAwaiter().GetResult());
    }

    private RoomId SeedRoom(RoomKind kind, bool closed = false, bool managed = false, long history = 0)
    {
        RoomId roomId = RoomId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        RoomRecord room = new()
        {
            OrganizationId = _organization,
            Id = roomId,
            Kind = kind,
            Name = kind == RoomKind.Direct ? null : "room",
            CreatedBy = _owner,
            CreatedAt = now,
            MemberCount = 2,
            LastSeq = history,
            AllowNewMemberHistory = true,
            MemberPermissions = RoomMemberPermissions.All,
            ManagedSource = managed ? "unit:class" : null,
            ClosedAt = closed ? now : null,
        };
        RoomMemberRecord Row(MemberId id, RoomMemberRole role) => new()
        {
            OrganizationId = _organization,
            RoomId = roomId,
            MemberId = id,
            Role = role,
            JoinedAt = now,
        };
        _chat.SeedRoom(room, Row(_owner, RoomMemberRole.Owner), Row(_member, RoomMemberRole.Member));
        return roomId;
    }

    private MemberId SeedMember(OrganizationId organization, string displayName)
    {
        MemberId memberId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = $"slug-{organization.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        _identity.EnsureSystemRolesSeededAsync(organization, SystemRoleCatalog.CreateSystemRoles(organization, now)).GetAwaiter().GetResult();
        RoleId roleId = _identity.ListOrganizationRolesAsync(organization).GetAwaiter().GetResult()
            .First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
        return memberId;
    }

    private RequestContext Context(OrganizationId organization, MemberId memberId, string? permission = null)
    {
        OrganizationRoleDefinition custom = new()
        {
            Id = RoleId.NewVersion7(),
            OrganizationId = organization,
            Slug = "custom",
            DisplayName = "Custom",
            Priority = 10,
            AuthorityTier = PermissionLevel.GUEST,
            Permissions = permission is null ? [Permissions.ChatMessagePost] : [permission],
        };
        return new RequestContext(
            organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([custom]),
            1,
            1UL,
            CancellationToken.None);
    }
}
