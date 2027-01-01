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

namespace Nx.Application.Tests.Chat.Messages.Notifications;

/// <summary>Service-level tests for the per-member room notification level write.</summary>
public sealed class RoomNotifyLevelServiceTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();
    private readonly MemberId _carol = MemberId.NewVersion7();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _store;
    private readonly MemberTargetValidationCharacterizationTests.RecordingRealtimePublisher _realtime = new();
    private readonly ChatTestServices _chat;

    public RoomNotifyLevelServiceTests()
    {
        _store = new InMemoryChatStore(_time, _identity);
        this.Seed(_alice, "Alice", OrganizationRole.Owner);
        this.Seed(_bob, "Bob", OrganizationRole.Member);
        this.Seed(_carol, "Carol", OrganizationRole.Member);
        _chat = ChatRoomServiceComposer.Create(_store, _identity, _realtime, _time);
    }

    [Fact]
    public async Task SetRoomNotifyLevel_EmptyRoomId_ReturnsInvalid()
    {
        OpStatus status = await _chat.SetRoomNotifyLevelAsync(this.Ctx(_alice), default, NotifyLevel.All).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, status);
    }

    [Theory]
    [InlineData((byte)4)]
    [InlineData((byte)255)]
    public async Task SetRoomNotifyLevel_UndefinedLevel_ReturnsInvalid(byte raw)
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);
        OpStatus status = await _chat.SetRoomNotifyLevelAsync(this.Ctx(_alice), room, (NotifyLevel)raw).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(NotifyLevel.Default, await this.LevelOfAsync(_alice, room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetRoomNotifyLevel_NonMember_ReturnsNotFound()
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);
        OpStatus status = await _chat.SetRoomNotifyLevelAsync(this.Ctx(_carol), room, NotifyLevel.None).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, status);
        OpStatus unknown = await _chat.SetRoomNotifyLevelAsync(this.Ctx(_alice), RoomId.NewVersion7(), NotifyLevel.None).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, unknown);
    }

    [Fact]
    public async Task SetRoomNotifyLevel_Member_StoresLevelAndPublishesMetadataUpdatedToCallerOnly()
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);
        _realtime.ListEvents.Clear();

        OpStatus status = await _chat.SetRoomNotifyLevelAsync(this.Ctx(_bob), room, NotifyLevel.Mentions).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(NotifyLevel.Mentions, await this.LevelOfAsync(_bob, room).ConfigureAwait(true));
        Assert.Equal(NotifyLevel.Default, await this.LevelOfAsync(_alice, room).ConfigureAwait(true));
        (OrganizationId OrganizationId, MemberId MemberId, RoomId RoomId, RoomListChangeKind Kind, long LastReadSeq, int MentionCount) published =
            Assert.Single(_realtime.ListEvents);
        Assert.Equal(_bob, published.MemberId);
        Assert.Equal(room, published.RoomId);
        Assert.Equal(RoomListChangeKind.MetadataUpdated, published.Kind);
    }

    [Fact]
    public async Task SetRoomNotifyLevel_SameLevelTwice_IsOkBothTimes()
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _chat.SetRoomNotifyLevelAsync(this.Ctx(_bob), room, NotifyLevel.All).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _chat.SetRoomNotifyLevelAsync(this.Ctx(_bob), room, NotifyLevel.All).ConfigureAwait(true));
        Assert.Equal(NotifyLevel.All, await this.LevelOfAsync(_bob, room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetRoomNotifyLevel_DoesNotChangePinMuteOrHide()
    {
        RoomId room = await this.CreateChannelAsync().ConfigureAwait(true);
        RequestContext bob = this.Ctx(_bob);
        Assert.Equal(OpStatus.Ok, await _chat.SetRoomPreferenceAsync(bob, room, true, -1, true).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await _chat.SetRoomNotifyLevelAsync(bob, room, NotifyLevel.None).ConfigureAwait(true));

        RoomSummaryRecord summary = await this.SummaryOfAsync(_bob, room).ConfigureAwait(true);
        Assert.True(summary.IsPinned);
        Assert.Equal(-1L, summary.MutedUntilUnixMs);
        Assert.True(summary.IsHidden);
        Assert.Equal(NotifyLevel.None, summary.NotifyLevel);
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

    private async Task<RoomSummaryRecord> SummaryOfAsync(MemberId member, RoomId room)
    {
        IReadOnlyList<RoomSummaryRecord> rooms = await _store.SyncRoomsAsync(_organization, member, CancellationToken.None).ConfigureAwait(true);
        return rooms.Single(r => r.RoomId == room);
    }

    private async Task<NotifyLevel> LevelOfAsync(MemberId member, RoomId room)
        => (await this.SummaryOfAsync(member, room).ConfigureAwait(true)).NotifyLevel;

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
        string slug = role == OrganizationRole.Owner ? SystemRoleCatalog.OwnerSlug : SystemRoleCatalog.MemberSlug;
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

    private RequestContext Ctx(MemberId memberId)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(_organization, DateTimeOffset.UtcNow);
        OrganizationRoleDefinition[] assigned = [.. roles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            77,
            CancellationToken.None);
    }
}
