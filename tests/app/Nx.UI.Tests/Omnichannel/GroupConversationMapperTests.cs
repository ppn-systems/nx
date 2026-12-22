// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Text;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Maps group conversation and sender fields from socket snapshots to client models.</summary>
public sealed class GroupConversationMapperTests
{
    private static readonly Guid s_contact = Guid.Parse("01930000-0000-7000-8000-00000000abcd");

    [Fact]
    public void MapConversation_Group_SetsIsGroupAndMemberCount()
    {
        ConversationRoomItem room = MapConversation(ChannelConversationKind.Group, "Nhóm lớp", 5, new LocalizationService());

        Assert.True(room.IsGroup);
        Assert.Equal(5, room.GroupMemberCount);
        Assert.Equal("Nhóm lớp", room.Title);
    }

    [Fact]
    public void MapConversation_Direct_IsNotGroup()
    {
        ConversationRoomItem room = MapConversation(ChannelConversationKind.Direct, "Khách", 0, new LocalizationService());

        Assert.False(room.IsGroup);
        Assert.Equal(0, room.GroupMemberCount);
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Nhóm")]
    [InlineData(AppLocale.English, "Group")]
    public void MapConversation_GroupWithEmptyName_UsesLocalizedFallback_Vi_And_En(AppLocale locale, string expected)
    {
        ConversationRoomItem room = MapConversation(ChannelConversationKind.Group, string.Empty, 3, new LocalizationService { Locale = locale });

        Assert.Equal(expected, room.Title);
        Assert.DoesNotContain(s_contact.ToString("N")[..6], room.Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MapConversation_DirectWithEmptyName_KeepsHexFallback()
    {
        LocalizationService loc = new();
        ConversationRoomItem room = MapConversation(ChannelConversationKind.Direct, string.Empty, 0, loc);

        Assert.Equal(loc.Format("FallbackMemberNameFormat", s_contact.ToString("N")[..6]), room.Title);
    }

    [Fact]
    public void MapMessage_GroupInbound_UsesSenderNameAndStableDistinctSenderIds()
    {
        ConversationRoomItem room = GroupRoom();

        ChatMessageItem a1 = MapInbound(room, "zalo-user-a", "Anh An", null);
        ChatMessageItem a2 = MapInbound(room, "zalo-user-a", "Anh An", null);
        ChatMessageItem b = MapInbound(room, "zalo-user-b", "Chị Bình", null);

        Assert.Equal("Anh An", a1.SenderName);
        Assert.Equal("Chị Bình", b.SenderName);
        Assert.Equal(a1.SenderId, a2.SenderId);
        Assert.NotEqual(a1.SenderId, b.SenderId);
        Assert.NotEqual(room.ChannelContactId, a1.SenderId);
        Assert.NotEqual(room.ChannelContactId, b.SenderId);
    }

    [Fact]
    public void MapMessage_GroupInbound_DoesNotCarryTheRawProviderId()
    {
        ChatMessageItem item = MapInbound(GroupRoom(), "zalo-user-a", "Anh An", null);

        Assert.DoesNotContain("zalo-user-a", item.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Thành viên")]
    [InlineData(AppLocale.English, "Member")]
    public void MapMessage_GroupInbound_EmptySenderName_UsesLocalizedMember_Vi_And_En(AppLocale locale, string expected)
    {
        ChatMessageItem item = MapInbound(GroupRoom(), "zalo-user-a", string.Empty, new LocalizationService { Locale = locale });

        Assert.Equal(expected, item.SenderName);
    }

    [Fact]
    public void MapMessage_GroupInbound_EmptyProviderId_FallsBackToContactId()
    {
        ConversationRoomItem room = GroupRoom();

        ChatMessageItem item = MapInbound(room, string.Empty, "Anh An", null);

        Assert.Equal(room.ChannelContactId, item.SenderId);
        Assert.Equal("Anh An", item.SenderName);
    }

    [Fact]
    public void MapMessage_DirectInbound_IgnoresSenderFields()
    {
        ConversationRoomItem room = GroupRoom() with { IsGroup = false, GroupMemberCount = 0 };

        ChatMessageItem item = MapInbound(room, "zalo-user-a", "Anh An", new LocalizationService());

        Assert.Equal(room.Title, item.SenderName);
        Assert.Equal(room.ChannelContactId, item.SenderId);
    }

    [Fact]
    public void MapMessage_Outbound_InGroup_IsUnchanged()
    {
        ConversationRoomItem room = GroupRoom();
        Guid me = Guid.NewGuid();
        ChannelMessageSnapshot m = Snapshot(MessageDirection.Outbound, me, "zalo-user-a", "Anh An");

        ChatMessageItem item = OmnichannelModelMapper.MapMessage(m, room, me, "Tôi", new Dictionary<Guid, string>(), new LocalizationService());

        Assert.Equal(me, item.SenderId);
        Assert.Equal("Tôi", item.SenderName);
        Assert.True(item.IsMine);
    }

    [Fact]
    public void GroupSenderIdentity_IsDeterministicAndEmptyIsEmpty()
    {
        Assert.Equal(GroupSenderIdentity.ToSenderId("abc"), GroupSenderIdentity.ToSenderId("abc"));
        Assert.NotEqual(GroupSenderIdentity.ToSenderId("abc"), GroupSenderIdentity.ToSenderId("abd"));
        Assert.NotEqual(Guid.Empty, GroupSenderIdentity.ToSenderId("abc"));
        Assert.Equal(Guid.Empty, GroupSenderIdentity.ToSenderId(string.Empty));
        Assert.Equal(Guid.Empty, GroupSenderIdentity.ToSenderId("   "));
    }

    internal static ConversationRoomItem GroupRoom()
        => new()
        {
            RoomId = Guid.NewGuid(),
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Nhóm lớp",
            ChannelContactId = s_contact,
            IsGroup = true,
            GroupMemberCount = 5,
        };

    [Fact]
    public void MapConversation_Group_CarriesTheContactAvatarObjectId()
    {
        Guid avatar = Guid.Parse("01930000-0000-7000-8000-00000000e777");

        ConversationRoomItem room = MapGroupWithAvatar(avatar);

        Assert.True(room.IsGroup);
        Assert.Equal(avatar, room.AvatarObjectId);
    }

    [Fact]
    public void MapConversation_Group_WithoutAvatar_HasEmptyAvatarObjectId()
    {
        ConversationRoomItem room = MapGroupWithAvatar(Guid.Empty);

        Assert.True(room.IsGroup);
        Assert.Equal(Guid.Empty, room.AvatarObjectId);
    }

    private static ConversationRoomItem MapConversation(ChannelConversationKind kind, string name, int count, LocalizationService loc)
    {
        ConversationSnapshot s = new(
            Guid.NewGuid(), Guid.NewGuid(), ChannelKind.ZaloPersonal, s_contact, name, Guid.Empty, 1, 0, 0, 0, string.Empty, [], [], kind, count);
        return OmnichannelModelMapper.MapConversation(s, new Dictionary<Guid, string>(), loc, sendUnavailable: false);
    }

    private static ConversationRoomItem MapGroupWithAvatar(Guid avatarObjectId)
    {
        ConversationSnapshot s = new(
            Guid.NewGuid(), Guid.NewGuid(), ChannelKind.ZaloPersonal, s_contact, "Nhóm lớp", avatarObjectId, 1, 0, 0, 0, string.Empty, [], [], ChannelConversationKind.Group, 5);
        return OmnichannelModelMapper.MapConversation(s, new Dictionary<Guid, string>(), new LocalizationService(), sendUnavailable: false);
    }

    private static ChannelMessageSnapshot Snapshot(MessageDirection direction, Guid sender, string providerId, string displayName)
        => new(
            Guid.NewGuid(), Guid.NewGuid(), 1, direction, sender, Guid.Empty, "hi", Guid.Empty, string.Empty, string.Empty, 0,
            DeliveryState.Sent, 1_700_000_000_000, Guid.Empty, false, Reaction.None, Reaction.None, providerId, displayName);

    private static ChatMessageItem MapInbound(ConversationRoomItem room, string providerId, string displayName, LocalizationService? loc)
        => OmnichannelModelMapper.MapMessage(
            Snapshot(MessageDirection.Inbound, Guid.Empty, providerId, displayName), room, Guid.NewGuid(), "Tôi", new Dictionary<Guid, string>(), loc);
}
