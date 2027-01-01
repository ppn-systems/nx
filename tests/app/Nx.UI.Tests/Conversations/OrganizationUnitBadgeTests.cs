// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Conversations;

public sealed class OrganizationUnitBadgeTests
{
    [Theory]
    [InlineData(OrganizationUnitKind.Class, "Room_UnitBadge_Class")]
    [InlineData(OrganizationUnitKind.Campus, "Room_UnitBadge_Campus")]
    [InlineData(OrganizationUnitKind.Team, "Room_UnitBadge_Team")]
    public void Formatter_ReturnsLocalizedText_ForManagedKinds(OrganizationUnitKind kind, string key)
    {
        LocalizationService loc = new();

        string text = UnitBadgeFormatter.Format(kind, loc);

        Assert.Equal(loc.Get(key), text);
        Assert.NotEmpty(text);
    }

    [Fact]
    public void Formatter_ReturnsEmpty_ForOrdinaryRooms()
        => Assert.Empty(UnitBadgeFormatter.Format(OrganizationUnitKind.None, new LocalizationService()));

    [Fact]
    public void ListItem_HasUnitBadge_OnlyWhenTextSet()
    {
        ConversationListItemViewModel plain = Item(string.Empty);
        ConversationListItemViewModel managed = Item("Lớp");

        Assert.False(plain.HasUnitBadge);
        Assert.True(managed.HasUnitBadge);
        Assert.Equal("Lớp", managed.UnitBadgeText);
    }

    [Fact]
    public void WorkspaceModelMapper_CopiesManagedUnitKind()
    {
        Guid roomId = Guid.NewGuid();
        ChatRoomSummarySnapshot snapshot = new(
            roomId, RoomKind.PrivateChannel, "Lớp 10A", string.Empty, Guid.Empty, 0, 3,
            RoomMemberRole.Member, 0, 0, 0, 0, ManagedUnitKind: OrganizationUnitKind.Class);

        ConversationRoomItem item = WorkspaceModelMapper.MapRoomSummary(snapshot, Guid.Empty, new LocalizationService(), DateTimeOffset.UnixEpoch);

        Assert.Equal(OrganizationUnitKind.Class, item.ManagedUnitKind);
    }

    [Fact]
    public void LocalStoreJson_RoundTripsManagedUnitKind_AndReadsLegacyPayloads()
    {
        ConversationRoomItem room = new()
        {
            RoomId = Guid.NewGuid(),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "Đội A",
            ManagedUnitKind = OrganizationUnitKind.Team,
        };

        string json = JsonSerializer.Serialize(room, LocalStoreJsonContext.Default.ConversationRoomItem);
        ConversationRoomItem? back = JsonSerializer.Deserialize(json, LocalStoreJsonContext.Default.ConversationRoomItem);
        Assert.Equal(OrganizationUnitKind.Team, back?.ManagedUnitKind);

        string legacy = json.Replace("\"ManagedUnitKind\":3,", string.Empty, StringComparison.Ordinal)
            .Replace(",\"ManagedUnitKind\":3", string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("ManagedUnitKind", legacy, StringComparison.Ordinal);
        ConversationRoomItem? old = JsonSerializer.Deserialize(legacy, LocalStoreJsonContext.Default.ConversationRoomItem);
        Assert.Equal(OrganizationUnitKind.None, old?.ManagedUnitKind);
    }

    private static ConversationListItemViewModel Item(string badge)
        => new(
            Guid.NewGuid(), ConversationKind.PrivateChannel, null, "t", "T", 0,
            false, false, string.Empty, string.Empty, string.Empty, string.Empty, 0, 0)
        {
            UnitBadgeText = badge,
        };
}
