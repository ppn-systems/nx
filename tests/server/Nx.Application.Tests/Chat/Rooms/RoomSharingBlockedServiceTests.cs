// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Application.Tests.Identity.Members;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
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

/// <summary>Service-level tests for the per-room "block sharing" flag write.</summary>
public sealed class RoomSharingBlockedServiceTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly MemberId _carol = MemberId.NewVersion7();
    private readonly MemberId _dave = MemberId.NewVersion7();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _store;
    private readonly MemberTargetValidationCharacterizationTests.RecordingRealtimePublisher _realtime = new();
    private readonly ChatTestServices _chat;

    public RoomSharingBlockedServiceTests()
    {
        _store = new InMemoryChatStore(_time, _identity);
        this.Seed(_alice, "Alice", OrganizationRole.Owner);
        this.Seed(_bob, "Bob", OrganizationRole.Member);
        this.Seed(_carol, "Carol", OrganizationRole.Member);
        _chat = ChatTestServicesFactory.Create(_store, _identity, _realtime, _time);
    }

    [Fact]
    public async Task SetRoomSharingBlocked_RoomOwner_StoresFlagBumpsMetadataVersionAndPublishesMetadataUpdatedToEveryMember()
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);
        long before = (await _store.GetRoomAsync(_organization, room).ConfigureAwait(true))!.MetadataVersion;
        _realtime.ListEvents.Clear();

        OpStatus status = await _chat.SetRoomSharingBlockedAsync(this.Ctx(_alice), room, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(await this.FlagOfAsync(_alice, room).ConfigureAwait(true));
        Assert.True(await this.FlagOfAsync(_bob, room).ConfigureAwait(true));
        Assert.Equal(before + 1, (await _store.GetRoomAsync(_organization, room).ConfigureAwait(true))!.MetadataVersion);
        Assert.Equal(2, _realtime.ListEvents.Count);
        Assert.All(_realtime.ListEvents, e =>
        {
            Assert.Equal(room, e.RoomId);
            Assert.Equal(RoomListChangeKind.MetadataUpdated, e.Kind);
        });
        Assert.Equal(
            new HashSet<MemberId> { _alice, _bob },
            [.. _realtime.ListEvents.Select(e => e.MemberId)]);
    }

    [Fact]
    public async Task SetRoomSharingBlocked_RegularMemberOfChannel_ReturnsForbiddenAndLeavesFlagOff()
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);

        OpStatus status = await _chat.SetRoomSharingBlockedAsync(this.Ctx(_bob), room, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.False(await this.FlagOfAsync(_alice, room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetRoomSharingBlocked_OrganizationAdminWhoIsNotAMemberOrModerator_Succeeds()
    {
        this.Seed(_dave, "Dave", OrganizationRole.Admin);
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);

        OpStatus status = await _chat.SetRoomSharingBlockedAsync(this.Ctx(_dave, role: OrganizationRole.Admin), room, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(await this.FlagOfAsync(_alice, room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetRoomSharingBlocked_OrganizationOwnerWhoIsNotAMember_Succeeds()
    {
        this.Seed(_dave, "Dave", OrganizationRole.Owner);
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);

        OpStatus status = await _chat.SetRoomSharingBlockedAsync(this.Ctx(_dave, role: OrganizationRole.Owner), room, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(await this.FlagOfAsync(_alice, room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetRoomSharingBlocked_DirectRoomMember_Succeeds()
    {
        OpenRoomResult opened = await _chat.OpenDirectRoomAsync(this.Ctx(_alice), _bob).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, opened.Status);

        OpStatus status = await _chat.SetRoomSharingBlockedAsync(this.Ctx(_bob), opened.RoomId, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.True(await this.FlagOfAsync(_alice, opened.RoomId).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetRoomSharingBlocked_CallerFromOtherOrganization_DoesNotChangeRoom()
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);

        OpStatus status = await _chat.SetRoomSharingBlockedAsync(this.Ctx(_alice, OrganizationId.NewVersion7()), room, true).ConfigureAwait(true);

        Assert.NotEqual(OpStatus.Ok, status);
        Assert.False(await this.FlagOfAsync(_alice, room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetRoomSharingBlocked_SameValue_ReturnsOkWithoutPublishing()
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);
        _realtime.ListEvents.Clear();

        OpStatus status = await _chat.SetRoomSharingBlockedAsync(this.Ctx(_alice), room, false).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Empty(_realtime.ListEvents);
    }

    [Fact]
    public async Task SetRoomSharingBlocked_EmptyRoomId_ReturnsInvalid()
    {
        OpStatus status = await _chat.SetRoomSharingBlockedAsync(this.Ctx(_alice), default, true).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, status);
    }

    [Fact]
    public async Task SetRoomSharingBlocked_ArchivedRoom_ReturnsNotFound()
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _chat.DeleteRoomAsync(this.Ctx(_alice), room).ConfigureAwait(true));

        OpStatus status = await _chat.SetRoomSharingBlockedAsync(this.Ctx(_alice), room, true).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
    }

    private async Task<RoomId> CreateChannelAsync()
    {
        RequestContext alice = this.Ctx(_alice);
        OpenRoomResult created = await _chat.CreateChannelAsync(
            alice,
            new CreateChannelCommand { Name = "Engineering", Topic = "Core", Kind = RoomKind.PublicChannel }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(OpStatus.Ok, await _chat.AddRoomMembersAsync(alice, created.RoomId, [_bob]).ConfigureAwait(true));
        return created.RoomId;
    }

    private async Task<bool> FlagOfAsync(MemberId member, RoomId room)
        => (await this.SummaryOfAsync(member, room).ConfigureAwait(true)).IsSharingBlocked;

    private async Task<RoomSummaryRecord> SummaryOfAsync(MemberId member, RoomId room)
    {
        IReadOnlyList<RoomSummaryRecord> rooms = await _store.SyncRoomsAsync(_organization, member, CancellationToken.None).ConfigureAwait(true);
        return rooms.Single(r => r.RoomId == room);
    }

    private void Seed(MemberId memberId, string name, OrganizationRole role)
    {
        DateTimeOffset now = _time.GetUtcNow();
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = _organization.Value.ToString("N")[..8],
            Name = "Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(_organization, now);
        _identity.EnsureSystemRolesSeededAsync(_organization, roles).GetAwaiter().GetResult();
        string slug = role switch
        {
            OrganizationRole.Owner => SystemRoleCatalog.OwnerSlug,
            OrganizationRole.Admin => SystemRoleCatalog.AdminSlug,
            OrganizationRole.Member or OrganizationRole.Guest or _ => SystemRoleCatalog.MemberSlug,
        };
        RoleId roleId = roles.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = memberId,
                DisplayName = name,
                EmailNormalized = $"{name.ToLowerInvariant()}@example.com",
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
    }

    private RequestContext Ctx(MemberId memberId, OrganizationId? organization = null, OrganizationRole role = OrganizationRole.Member)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(_organization, DateTimeOffset.UtcNow);
        OrganizationRoleDefinition[] assigned = [.. roles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            organization ?? _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            77,
            CancellationToken.None);
    }
}
