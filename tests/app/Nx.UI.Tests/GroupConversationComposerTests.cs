// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

/// <summary>The composer and forward targets are switched off for group conversations by data.</summary>
public sealed class GroupConversationComposerTests
{
    [Theory]
    [InlineData(AppLocale.Vietnamese, "Hội thoại nhóm hiện chỉ có thể xem, chưa thể trả lời.")]
    [InlineData(AppLocale.English, "This group conversation is view-only for now; replying is not available yet.")]
    public async Task GroupRoom_BlocksComposer_AndSendsNothing(AppLocale locale, string expectedText)
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Loc.Locale = locale;
            h.Vm.ComposerText = "hi";

            Assert.True(h.Vm.IsSendBlocked);
            Assert.False(h.Vm.IsComposerInputEnabled);
            Assert.False(h.Vm.CanSendMessage);
            Assert.Equal(expectedText, h.Vm.SendUnavailableText);

            await h.Vm.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.DoesNotContain(
                h.Session.ReceivedCalls(),
                c => c.GetMethodInfo().Name.StartsWith("Send", StringComparison.Ordinal) && c.GetMethodInfo().Name != "SendTypingAsync");
        }
    }

    [Fact]
    public async Task DirectRoom_KeepsComposerLive()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.ComposerText = "hi";

            Assert.False(h.Vm.IsSendBlocked);
            Assert.True(h.Vm.IsComposerInputEnabled);
            Assert.True(h.Vm.CanSendMessage);
        }
    }

    [Fact]
    public async Task GroupRoom_HeaderSubtitle_IsMemberCount_OrFallbackWhenUnknown()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal("5 thành viên", h.Vm.ActiveRoomSubtitle);
        }

        ChannelRecallMenuTimelineTests.Harness unknown = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true, groupMemberCount: 0).ConfigureAwait(true);
        await using (unknown.Vm.ConfigureAwait(true))
        {
            Assert.Equal("Nhóm", unknown.Vm.ActiveRoomSubtitle);
        }
    }

    [Fact]
    public void ShareModal_OffersDirectRoom_NotGroupRoom()
    {
        LocalizationService loc = new();
        ShareMessageModalViewModel modal = new(loc, static (_, _, _) => Task.CompletedTask);
        ConversationRoomItem direct = Room("Khách", isGroup: false);
        ConversationRoomItem group = Room("Nhóm lớp", isGroup: true);
        ChatMessageItem source = ChannelRecallMenuTimelineTests.Own();

        modal.Open(source, [direct, group], []);

        Assert.Contains(modal.FilteredTargets, t => t.RoomId == direct.RoomId);
        Assert.DoesNotContain(modal.FilteredTargets, t => t.RoomId == group.RoomId);
    }

    [Fact]
    public void ListItem_CarriesGroupFlag()
    {
        ConversationRoomItem group = Room("Nhóm lớp", isGroup: true);
        ConversationListItemViewModel row = new(
            group.RoomId, group.Kind, group.ExternalChannel, group.Title, "N", 0, false, false, false, string.Empty, string.Empty, string.Empty, string.Empty, 0, 0)
        {
            IsGroup = true,
        };

        Assert.True(row.IsGroup);
    }

    private static ConversationRoomItem Room(string title, bool isGroup)
        => new()
        {
            RoomId = Guid.NewGuid(),
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = title,
            IsGroup = isGroup,
        };
}
