// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Xunit;

namespace Nx.UI.Tests.Workspace;

public sealed class IncomingNotificationPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    // Columns: plain, direct @you, @all, quote-reply to me. Mirrors NotificationPolicyClientParityTests on the server.
    public static TheoryData<ConversationKind, NotifyLevel, bool, bool, bool, bool> Matrix() => new()
    {
        { ConversationKind.Direct, NotifyLevel.Default, true, true, true, true },
        { ConversationKind.Direct, NotifyLevel.All, true, true, true, true },
        { ConversationKind.Direct, NotifyLevel.Mentions, true, true, true, true },
        { ConversationKind.Direct, NotifyLevel.None, false, true, false, false },
        { ConversationKind.PrivateChannel, NotifyLevel.Default, true, true, true, true },
        { ConversationKind.PrivateChannel, NotifyLevel.All, true, true, true, true },
        { ConversationKind.PrivateChannel, NotifyLevel.Mentions, false, true, true, true },
        { ConversationKind.PrivateChannel, NotifyLevel.None, false, true, false, false },
        { ConversationKind.PublicChannel, NotifyLevel.Default, false, true, true, true },
        { ConversationKind.PublicChannel, NotifyLevel.All, true, true, true, true },
        { ConversationKind.PublicChannel, NotifyLevel.Mentions, false, true, true, true },
        { ConversationKind.PublicChannel, NotifyLevel.None, false, true, false, false },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void ShouldNotify_MatchesServerParityMatrix(ConversationKind kind, NotifyLevel level, bool plain, bool direct, bool all, bool quote)
    {
        ConversationRoomItem room = Room(kind, level);

        Assert.Equal(plain, IncomingNotificationPolicy.ShouldNotify(room, Message(), false));
        Assert.Equal(direct, IncomingNotificationPolicy.ShouldNotify(room, Message(mentionsMe: true, direct: true), false));
        Assert.Equal(all, IncomingNotificationPolicy.ShouldNotify(room, Message(mentionsMe: true, direct: false), false));
        Assert.Equal(quote, IncomingNotificationPolicy.ShouldNotify(room, Message(), true));
    }

    [Fact]
    public void Resolve_Default_DirectAndPrivateAreAllPublicIsMentions()
    {
        Assert.Equal(NotifyLevel.All, RoomNotifyLevelDefaults.Resolve(ConversationKind.Direct, NotifyLevel.Default));
        Assert.Equal(NotifyLevel.All, RoomNotifyLevelDefaults.Resolve(ConversationKind.PrivateChannel, NotifyLevel.Default));
        Assert.Equal(NotifyLevel.Mentions, RoomNotifyLevelDefaults.Resolve(ConversationKind.PublicChannel, NotifyLevel.Default));
        Assert.Equal(NotifyLevel.None, RoomNotifyLevelDefaults.Resolve(ConversationKind.PublicChannel, NotifyLevel.None));
    }

    [Fact]
    public void ShouldNotify_PublicChannelDefaultLevel_PlainMessage_IsFalse()
        => Assert.False(IncomingNotificationPolicy.ShouldNotify(Room(ConversationKind.PublicChannel, NotifyLevel.Default), Message(), false));

    [Fact]
    public void ShouldNotify_NoneLevel_AtAll_IsFalse()
        => Assert.False(IncomingNotificationPolicy.ShouldNotify(Room(ConversationKind.PrivateChannel, NotifyLevel.None), Message(mentionsMe: true), false));

    [Fact]
    public void ShouldNotify_NoneLevel_DirectMention_IsTrue()
        => Assert.True(IncomingNotificationPolicy.ShouldNotify(
            Room(ConversationKind.PrivateChannel, NotifyLevel.None),
            Message(mentionsMe: true, direct: true),
            false));

    [Fact]
    public void ShouldNotify_ActiveMute_AllLevelDirectMention_IsFalse()
    {
        ConversationRoomItem room = Room(ConversationKind.PrivateChannel, NotifyLevel.All) with { IsMuted = true, MutedUntilUtc = s_now.AddHours(1) };
        Assert.False(IncomingNotificationPolicy.ShouldNotify(room, Message(mentionsMe: true, direct: true), false));
    }

    [Fact]
    public void ShouldNotify_ExpiredTimedMute_AllLevel_IsTrue()
    {
        ConversationRoomItem room = Room(ConversationKind.PrivateChannel, NotifyLevel.All) with { IsMuted = true, MutedUntilUtc = s_now.AddHours(-1) };
        Assert.True(IncomingNotificationPolicy.ShouldNotify(room, Message(), false));
    }

    [Fact]
    public void ShouldNotify_IndefiniteMute_IsFalse()
    {
        ConversationRoomItem room = Room(ConversationKind.PrivateChannel, NotifyLevel.All) with { IsMuted = true, MutedUntilUtc = DateTimeOffset.MaxValue };
        Assert.False(IncomingNotificationPolicy.ShouldNotify(room, Message(mentionsMe: true, direct: true), false));
    }

    [Fact]
    public void ShouldNotify_OmnichannelRoom_IgnoresNotifyLevel()
    {
        ConversationRoomItem room = new()
        {
            RoomId = Guid.NewGuid(),
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            Title = "khach",
            NotifyLevel = NotifyLevel.None,
        };

        Assert.True(IncomingNotificationPolicy.ShouldNotify(room, CustomerMessage(), false));
        Assert.False(IncomingNotificationPolicy.ShouldNotify(room with { IsMuted = true }, CustomerMessage(), false));
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, false)]
    public void ShouldNotify_OmnichannelRoom_ForTheCustomerAndForANote_NotForAReply(bool fromCustomer, bool note, bool mine, bool expected)
    {
        ChatMessageItem message = Message() with { IsFromCustomer = fromCustomer, IsInternalNote = note, IsMine = mine };

        Assert.Equal(expected, IncomingNotificationPolicy.ShouldNotify(OmnichannelRoom(), message, false));
        Assert.False(IncomingNotificationPolicy.ShouldNotify(OmnichannelRoom() with { IsMuted = true, MutedUntilUtc = DateTimeOffset.MaxValue }, message, false));
    }

    [Fact]
    public void ShouldNotify_UnknownRoom_KeepsLegacyTrue()
        => Assert.True(IncomingNotificationPolicy.ShouldNotify(null, Message(), false));

    private static ConversationRoomItem Room(ConversationKind kind, NotifyLevel level) => new()
    {
        RoomId = Guid.Parse("01930000-0000-7000-8000-00000000e001"),
        Section = WorkspaceSection.InternalChat,
        Kind = kind,
        Title = "phong",
        NotifyLevel = level,
    };

    [Fact]
    public void ShouldNotify_MutedOmnichannelRoom_Timed_False_AfterExpiry_True()
    {
        ConversationRoomItem room = OmnichannelRoom() with { IsMuted = true, MutedUntilUtc = s_now.AddHours(1) };
        Assert.False(IncomingNotificationPolicy.ShouldNotify(room, CustomerMessage(), false));

        ConversationRoomItem expired = room with { MutedUntilUtc = s_now.AddHours(-1) };
        Assert.True(IncomingNotificationPolicy.ShouldNotify(expired, CustomerMessage(), false));
    }

    [Fact]
    public void ShouldNotify_MutedOmnichannelRoom_Forever_False()
    {
        ConversationRoomItem room = OmnichannelRoom() with { IsMuted = true, MutedUntilUtc = DateTimeOffset.MaxValue };
        Assert.False(IncomingNotificationPolicy.ShouldNotify(room, CustomerMessage(), false));
    }

    private static ConversationRoomItem OmnichannelRoom() => new()
    {
        RoomId = Guid.Parse("01930000-0000-7000-8000-00000000e002"),
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        Title = "khach",
    };

    private static ChatMessageItem CustomerMessage() => Message() with { IsFromCustomer = true };

    private static ChatMessageItem Message(bool mentionsMe = false, bool direct = false) => new()
    {
        MessageId = Guid.CreateVersion7(),
        RoomId = Guid.Parse("01930000-0000-7000-8000-00000000e001"),
        RoomSeq = 1,
        SenderId = Guid.NewGuid(),
        SenderName = "Đồng nghiệp",
        MentionsMe = mentionsMe,
        MentionsMeDirectly = direct,
        CreatedAtUtc = s_now,
    };
}
