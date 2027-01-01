// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Chat.Board;

/// <summary>Who may set a reminder that alerts a room, and which times are taken.</summary>
public sealed class ReminderServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 8, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly ChatTestServices _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _alice = MemberId.NewVersion7();
    private readonly MemberId _bob = MemberId.NewVersion7();

    public ReminderServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = ChatTestServicesFactory.Create(_chat, _identity, Substitute.For<IRealtimePublisher>(), _time);
        this.SeedMember(_alice);
        this.SeedMember(_bob);
    }

    [Fact]
    public async Task PastTime_IsInvalid_UnlessTheStoredOneIsSentBack()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        DateTimeOffset due = s_now.AddHours(1).AddTicks(1234);
        Assert.Equal(OpStatus.Invalid, (await this.ReminderAsync(_alice, room, null, s_now).ConfigureAwait(true)).Status);
        (_, RoomBoardItemRecord? item) = await this.ReminderAsync(_alice, room, null, due).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromHours(2));

        // The wire carries milliseconds only.
        DateTimeOffset echoed = DateTimeOffset.FromUnixTimeMilliseconds(due.ToUnixTimeMilliseconds());
        (OpStatus kept, RoomBoardItemRecord? changed) = await this.ReminderAsync(_alice, room, item!.Id, echoed).ConfigureAwait(true);
        (OpStatus moved, _) = await this.ReminderAsync(_alice, room, item.Id, echoed.AddMinutes(1)).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, due), (kept, changed!.DueAt!.Value));
        Assert.Equal(OpStatus.Invalid, moved);
    }

    [Fact]
    public async Task Note_StoresNoTime_AndAnUnknownOrDeletedIdStoresNothing()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        (_, RoomBoardItemRecord? note) = await _service
            .UpsertRoomBoardItemAsync(this.Context(_alice), null, room, RoomBoardItemKind.Note, "t", "c", s_now.AddDays(1), false)
            .ConfigureAwait(true);
        Assert.Null(note!.DueAt);

        Assert.Equal(OpStatus.NotFound, (await this.ReminderAsync(_alice, room, BoardItemId.NewVersion7(), s_now.AddDays(1)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await _service.DeleteRoomBoardItemAsync(this.Context(_alice), room, note.Id).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, (await this.ReminderAsync(_alice, room, note.Id, s_now.AddDays(1)).ConfigureAwait(true)).Status);
        (_, IReadOnlyList<RoomBoardItemRecord> items) = await _service.ListRoomBoardItemsAsync(this.Context(_alice), room).ConfigureAwait(true);
        Assert.Empty(items);
    }

    [Fact]
    public async Task EditBySomebodyElse_KeepsTheAuthorsName()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        (_, RoomBoardItemRecord? item) = await this.ReminderAsync(_alice, room, null, s_now.AddDays(1)).ConfigureAwait(true);

        (OpStatus status, RoomBoardItemRecord? changed) = await this.ReminderAsync(_bob, room, item!.Id, s_now.AddDays(2)).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, _alice, item.AuthorName), (status, changed!.AuthorId, changed.AuthorName));
    }

    [Fact]
    public async Task LargeRoom_KeepsRemindersForModeratorsAndOwners()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        (_, RoomBoardItemRecord? item) = await this.ReminderAsync(_alice, room, null, s_now.AddDays(1)).ConfigureAwait(true);
        _chat.SeedRoom((await _chat.GetRoomAsync(_organization, room).ConfigureAwait(true))! with { MemberCount = ChatDomainPolicy.LargeChannelMemberThreshold });

        Assert.Equal(OpStatus.Forbidden, (await this.ReminderAsync(_bob, room, null, s_now.AddDays(1)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await this.ReminderAsync(_bob, room, item!.Id, s_now.AddDays(2)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await _service.DeleteRoomBoardItemAsync(this.Context(_bob), room, item.Id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, (await this.ReminderAsync(_alice, room, null, s_now.AddDays(1)).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task LargeRoom_AllowsAModerator_AndAnOrganizationAdminWhoIsAPlainMember()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        _chat.SeedRoom((await _chat.GetRoomAsync(_organization, room).ConfigureAwait(true))! with { MemberCount = ChatDomainPolicy.LargeChannelMemberThreshold });

        (OpStatus admin, _) = await _service
            .UpsertRoomBoardItemAsync(this.Context(_bob, OrganizationRole.Admin), null, room, RoomBoardItemKind.Reminder, "t", "c", s_now.AddDays(1), false)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, admin);

        Assert.Equal(OpStatus.Ok, await _service.SetRoomMemberRoleAsync(this.Context(_alice), room, _bob, RoomMemberRole.Moderator).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, (await this.ReminderAsync(_bob, room, null, s_now.AddDays(1)).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task LargeRoom_DoesNotLetAPlainMemberTurnAReminderIntoANote()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        (_, RoomBoardItemRecord? item) = await this.ReminderAsync(_alice, room, null, s_now.AddDays(1)).ConfigureAwait(true);
        _chat.SeedRoom((await _chat.GetRoomAsync(_organization, room).ConfigureAwait(true))! with { MemberCount = ChatDomainPolicy.LargeChannelMemberThreshold });

        (OpStatus status, _) = await _service
            .UpsertRoomBoardItemAsync(this.Context(_bob), item!.Id, room, RoomBoardItemKind.Note, "t", "c", null, false)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
    }

    [Fact]
    public async Task ArchivedRoom_TakesNoChange()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        (_, RoomBoardItemRecord? item) = await this.ReminderAsync(_alice, room, null, s_now.AddDays(1)).ConfigureAwait(true);
        _chat.SeedRoom((await _chat.GetRoomAsync(_organization, room).ConfigureAwait(true))! with { ArchivedAt = s_now });

        Assert.Equal(OpStatus.NotFound, (await this.ReminderAsync(_alice, room, null, s_now.AddDays(1)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await _service.DeleteRoomBoardItemAsync(this.Context(_alice), room, item!.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task MemberWhoMayNotPost_MayNotSetAReminder()
    {
        RoomId room = await this.CreateRoomAsync().ConfigureAwait(true);
        _chat.SeedRoom((await _chat.GetRoomAsync(_organization, room).ConfigureAwait(true))! with { PostPolicy = RoomPostPolicy.ModeratorsOnly });

        Assert.Equal(OpStatus.Forbidden, (await this.ReminderAsync(_bob, room, null, s_now.AddDays(1)).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task DirectRoomWhereMessagesAreNoLongerAllowed_TakesNoReminder()
    {
        OpenRoomResult direct = await _service.OpenDirectRoomAsync(this.Context(_alice), _bob).ConfigureAwait(true);
        RoomId room = direct.RoomId;
        Assert.Equal(OpStatus.Ok, (await this.ReminderAsync(_alice, room, null, s_now.AddDays(1)).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Ok, await _service.SetStrangerMessagingPrivacyAsync(this.Context(_bob), allowStrangerMessages: false).ConfigureAwait(true));

        Assert.Equal(OpStatus.Forbidden, (await this.ReminderAsync(_alice, room, null, s_now.AddDays(1)).ConfigureAwait(true)).Status);
    }

    private RequestContext Context(MemberId member, OrganizationRole role = OrganizationRole.Member)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(_organization, s_now);
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            _organization,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1,
            CancellationToken.None);
    }

    private Task<(OpStatus Status, RoomBoardItemRecord? Item)> ReminderAsync(MemberId member, RoomId room, BoardItemId? itemId, DateTimeOffset due)
        => _service.UpsertRoomBoardItemAsync(this.Context(member), itemId, room, RoomBoardItemKind.Reminder, "t", "c", due, false);

    private async Task<RoomId> CreateRoomAsync()
    {
        OpenRoomResult room = await _service
            .CreateChannelAsync(this.Context(_alice), new CreateChannelCommand { Kind = RoomKind.PublicChannel, Name = "room-" + Guid.NewGuid().ToString("N") })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _service.AddRoomMembersAsync(this.Context(_alice), room.RoomId, [_bob]).ConfigureAwait(true));
        return room.RoomId;
    }

    private void SeedMember(MemberId member)
    {
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = $"slug-{_organization.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).GetAwaiter().GetResult();
        _identity.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = s_now,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).GetAwaiter().GetResult();
    }
}
