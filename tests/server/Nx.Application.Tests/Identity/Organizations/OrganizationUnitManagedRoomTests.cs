// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Identity.Organizations;

/// <summary>Managed (organization unit) rooms refuse every membership and name mutation, whoever the caller is.</summary>
public sealed class OrganizationUnitManagedRoomTests
{
    private readonly OrganizationUnitHarness _h = new();
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _admin = MemberId.NewVersion7();
    private readonly MemberId _roomOwner = MemberId.NewVersion7();
    private readonly MemberId _moderator = MemberId.NewVersion7();
    private readonly MemberId _member = MemberId.NewVersion7();
    private readonly MemberId _stranger = MemberId.NewVersion7();
    private readonly RoomId _roomId = RoomId.NewVersion7();

    public OrganizationUnitManagedRoomTests()
    {
        this._h.SeedMember(this._organization, this._admin, "Admin", OrganizationRole.Admin);
        this._h.SeedMember(this._organization, this._roomOwner, "Owner", OrganizationRole.Member);
        this._h.SeedMember(this._organization, this._moderator, "Moderator", OrganizationRole.Member);
        this._h.SeedMember(this._organization, this._member, "Member", OrganizationRole.Member);
        this._h.SeedMember(this._organization, this._stranger, "Stranger", OrganizationRole.Member);

        this._h.Chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = this._organization,
                Id = this._roomId,
                Kind = RoomKind.PrivateChannel,
                Name = "Lop 10A1",
                Topic = "topic",
                ManagedSource = "organization_unit:class",
                MemberCount = 4,
                MetadataVersion = 1,
                CreatedBy = this._admin,
                CreatedAt = this._h.Time.GetUtcNow(),
            },
            this.Member(this._admin, RoomMemberRole.Member),
            this.Member(this._roomOwner, RoomMemberRole.Owner),
            this.Member(this._moderator, RoomMemberRole.Moderator),
            this.Member(this._member, RoomMemberRole.Member));
    }

    private RoomMemberRecord Member(MemberId id, RoomMemberRole role)
        => new() { OrganizationId = this._organization, RoomId = this._roomId, MemberId = id, Role = role, JoinedAt = this._h.Time.GetUtcNow() };

    private RequestContext Ctx(MemberId id, OrganizationRole role) => OrganizationUnitHarness.ContextFor(this._organization, id, role);

    [Fact]
    public async Task ManagedRoom_Leave_IsForbidden()
        => Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.LeaveRoomAsync(this.Ctx(this._member, OrganizationRole.Member), this._roomId).ConfigureAwait(true));

    [Fact]
    public async Task ManagedRoom_RemoveRoomMember_IsForbidden_ForOwnerModeratorAndOrganizationAdmin()
    {
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.RemoveRoomMemberAsync(this.Ctx(this._roomOwner, OrganizationRole.Member), this._roomId, this._member).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.RemoveRoomMemberAsync(this.Ctx(this._moderator, OrganizationRole.Member), this._roomId, this._member).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.RemoveRoomMemberAsync(this.Ctx(this._admin, OrganizationRole.Admin), this._roomId, this._member).ConfigureAwait(true));
        Assert.NotNull(await this._h.Chat.GetRoomMemberAsync(this._organization, this._roomId, this._member).ConfigureAwait(true));
    }

    [Fact]
    public async Task ManagedRoom_AddMembers_ByRoomModerator_IsForbidden()
    {
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.AddRoomMembersAsync(this.Ctx(this._moderator, OrganizationRole.Member), this._roomId, [this._stranger]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.AddRoomMembersAsync(this.Ctx(this._roomOwner, OrganizationRole.Member), this._roomId, [this._stranger]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.AddRoomMembersAsync(this.Ctx(this._admin, OrganizationRole.Admin), this._roomId, [this._stranger]).ConfigureAwait(true));
        Assert.Null(await this._h.Chat.GetRoomMemberAsync(this._organization, this._roomId, this._stranger).ConfigureAwait(true));
    }

    [Fact]
    public async Task ManagedRoom_SendRoomInvitation_IsForbidden()
    {
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.SendRoomInvitationAsync(this.Ctx(this._moderator, OrganizationRole.Member), this._roomId, this._stranger).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.SendRoomInvitationAsync(this.Ctx(this._admin, OrganizationRole.Admin), this._roomId, this._stranger).ConfigureAwait(true));
    }

    [Fact]
    public async Task ManagedRoom_SetMemberRole_IsForbidden()
    {
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.SetRoomMemberRoleAsync(this.Ctx(this._roomOwner, OrganizationRole.Member), this._roomId, this._member, RoomMemberRole.Moderator).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.SetRoomMemberRoleAsync(this.Ctx(this._admin, OrganizationRole.Admin), this._roomId, this._member, RoomMemberRole.Moderator).ConfigureAwait(true));
        Assert.Equal(RoomMemberRole.Member, (await this._h.Chat.GetRoomMemberAsync(this._organization, this._roomId, this._member).ConfigureAwait(true))!.Role);
    }

    [Fact]
    public async Task ManagedRoom_UpdateRoomProfile_NameChange_IsForbidden_TopicChange_Ok()
    {
        Assert.Equal(
            OpStatus.Forbidden,
            await this._h.ChatService.UpdateRoomProfileAsync(this.Ctx(this._roomOwner, OrganizationRole.Member), this._roomId, "Another name", "topic", null).ConfigureAwait(true));
        Assert.Equal(
            OpStatus.Forbidden,
            await this._h.ChatService.UpdateRoomProfileAsync(this.Ctx(this._admin, OrganizationRole.Admin), this._roomId, "Another name", "topic", null).ConfigureAwait(true));

        Assert.Equal(
            OpStatus.Ok,
            await this._h.ChatService.UpdateRoomProfileAsync(this.Ctx(this._roomOwner, OrganizationRole.Member), this._roomId, "Lop 10A1", "new topic", null).ConfigureAwait(true));
        RoomRecord? room = await this._h.Chat.GetRoomAsync(this._organization, this._roomId).ConfigureAwait(true);
        Assert.Equal("Lop 10A1", room!.Name);
        Assert.Equal("new topic", room.Topic);
    }

    [Fact]
    public async Task ManagedRoom_DeleteRoom_ByOrganizationAdmin_IsForbidden()
    {
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.DeleteRoomAsync(this.Ctx(this._admin, OrganizationRole.Admin), this._roomId).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await this._h.ChatService.DeleteRoomAsync(this.Ctx(this._roomOwner, OrganizationRole.Member), this._roomId).ConfigureAwait(true));
        Assert.Null((await this._h.Chat.GetRoomAsync(this._organization, this._roomId).ConfigureAwait(true))!.ArchivedAt);
    }

    [Fact]
    public async Task ManagedRoom_MessagesFromRemovedMember_StayAndAreNotReadableByThem()
    {
        RequestContext admin = this.Ctx(this._admin, OrganizationRole.Admin);
        (_, Guid unitId, RoomId unitRoom) = await this._h.Service.UpsertUnitAsync(admin, Guid.Empty, OrganizationUnitKind.Class, "10B2").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(admin, unitId, [this._member, this._stranger], []).ConfigureAwait(true);

        SendMessageResult sent = await this._h.ChatService
            .SendMessageAsync(this.Ctx(this._member, OrganizationRole.Member), new SendMessageCommand { RoomId = unitRoom, ClientMessageId = Guid.CreateVersion7(), Body = "hello unit" })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, sent.Status);

        _ = await this._h.Service.ChangeUnitMembersAsync(admin, unitId, [], [this._member]).ConfigureAwait(true);

        SyncRoomResult removedRead = await this._h.ChatService.SyncRoomAsync(this.Ctx(this._member, OrganizationRole.Member), unitRoom, 0, 50).ConfigureAwait(true);
        Assert.NotEqual(OpStatus.Ok, removedRead.Status);
        Assert.Empty(removedRead.Messages);

        SyncRoomResult remainingRead = await this._h.ChatService.SyncRoomAsync(this.Ctx(this._stranger, OrganizationRole.Member), unitRoom, 0, 50).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, remainingRead.Status);
        Assert.Contains(remainingRead.Messages, m => m.Id == sent.MessageId);
    }
}
