// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline.Forwarding;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>The composer and forward targets follow the channel groups capability, by data.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class GroupConversationComposerTests
{
    [Fact]
    public async Task ZaloGroupRoom_ComposerIsLive_AndSendsText()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            ArrangeSend(h);
            h.Vm.MessageComposer.ComposerText = "hi";

            Assert.False(h.Vm.MessageComposer.IsSendBlocked);
            Assert.True(h.Vm.MessageComposer.IsComposerInputEnabled);
            Assert.True(h.Vm.MessageComposer.CanSendMessage);

            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.Received(1).SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), "hi", Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(),
                Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public async Task FacebookGroupRoom_ComposerStaysBlocked(AppLocale locale)
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.FacebookPage, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Loc.Locale = locale;
            h.Vm.MessageComposer.ComposerText = "hi";

            Assert.True(h.Vm.MessageComposer.IsSendBlocked);
            Assert.False(h.Vm.MessageComposer.IsComposerInputEnabled);
            Assert.False(h.Vm.MessageComposer.CanSendMessage);
            Assert.Equal(h.Loc.Get("OmnichannelSendUnavailableText"), h.Vm.MessageComposer.SendUnavailableText);

            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.DoesNotContain(
                h.Session.ReceivedCalls(),
                c => c.GetMethodInfo().Name.StartsWith("Send", StringComparison.Ordinal) && c.GetMethodInfo().Name != "SendTypingAsync");
        }
    }

    internal static void ArrangeSend(ChannelRecallMenuTimelineTests.Harness h)
        => _ = h.Session.SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(),
                Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult(ChannelRecallMenuTimelineTests.Own() with
            {
                MessageId = Guid.NewGuid(),
                RoomSeq = 2,
                IsMine = true,
                ClientMessageId = ci.ArgAt<Guid>(1),
                Body = ci.ArgAt<string>(2),
            }));

    [Fact]
    public async Task DirectRoom_KeepsComposerLive()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.ComposerText = "hi";

            Assert.False(h.Vm.MessageComposer.IsSendBlocked);
            Assert.True(h.Vm.MessageComposer.IsComposerInputEnabled);
            Assert.True(h.Vm.MessageComposer.CanSendMessage);
        }
    }

    [Fact]
    public async Task GroupRoom_HeaderSubtitle_IsMemberCount_OrFallbackWhenUnknown()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal("5 thành viên", h.Vm.Room.ActiveRoomSubtitle);
        }

        ChannelRecallMenuTimelineTests.Harness unknown = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true, groupMemberCount: 0).ConfigureAwait(true);
        await using (unknown.Vm.ConfigureAwait(true))
        {
            Assert.Equal("Nhóm", unknown.Vm.Room.ActiveRoomSubtitle);
        }
    }

    [Fact]
    public void ShareDialog_OffersZaloGroupRoom_ButNotAFacebookGroupRoom()
    {
        LocalizationService loc = new();
        ShareMessageDialogViewModel dialog = new(loc, static (_, _, _) => Task.CompletedTask);
        ConversationRoomItem direct = Room("Khách", isGroup: false);
        ConversationRoomItem zaloGroup = Room("Nhóm lớp", isGroup: true);
        ConversationRoomItem facebookGroup = Room("Nhóm FB", isGroup: true, ChannelKind.FacebookPage);
        ChatMessageItem source = ChannelRecallMenuTimelineTests.Own();

        dialog.Open(source, [direct, zaloGroup, facebookGroup], []);

        Assert.Contains(dialog.FilteredTargets, t => t.RoomId == direct.RoomId);
        Assert.Contains(dialog.FilteredTargets, t => t.RoomId == zaloGroup.RoomId);
        Assert.DoesNotContain(dialog.FilteredTargets, t => t.RoomId == facebookGroup.RoomId);
    }

    [Fact]
    public void ListItem_CarriesGroupFlag()
    {
        ConversationRoomItem group = Room("Nhóm lớp", isGroup: true);
        ConversationListItemViewModel row = new(
            group.RoomId, group.Kind, group.ExternalChannel, group.Title, "N", 0, false, false, string.Empty, string.Empty, string.Empty, string.Empty, 0, 0)
        {
            IsGroup = true,
        };

        Assert.True(row.IsGroup);
    }

    private static ConversationRoomItem Room(string title, bool isGroup, ChannelKind channel = ChannelKind.ZaloPersonal)
        => new()
        {
            RoomId = Guid.NewGuid(),
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = channel,
            Title = title,
            IsGroup = isGroup,
        };
}
