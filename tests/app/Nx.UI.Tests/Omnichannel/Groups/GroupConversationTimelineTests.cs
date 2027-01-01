// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Groups;

/// <summary>Group conversation bubbles are labelled per sender and offer per-message actions by channel capability.</summary>
public sealed class GroupConversationTimelineTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f501");
    private static readonly Guid s_senderA = GroupSenderIdentity.ToSenderId("provider-a");
    private static readonly Guid s_senderB = GroupSenderIdentity.ToSenderId("provider-b");
    private static readonly DateTimeOffset s_base = new(2026, 12, 19, 13, 28, 0, TimeSpan.Zero);

    [Fact]
    public async Task IncomingRuns_ShowSenderHeaderOncePerRun_WithInitialsAndLastBubbleAvatar()
    {
        ChatMessageItem first = Incoming(1, s_senderA, "Anh An", 0);
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(first, ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Incoming(2, s_senderA, "Anh An", 10));
            h.Raise(Incoming(3, s_senderB, "Chị Bình", 20));
            h.Raise(Incoming(4, s_senderA, "Anh An", 30));
            h.Raise(Incoming(5, s_senderA, "Anh An", 40));

            List<MessageEntryViewModel> entries = [.. h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];

            Assert.Equal(5, entries.Count);
            Assert.Equal([true, false, true, true, false], entries.Select(e => e.ShowSenderHeader));
            Assert.Equal(["Anh An", "Anh An", "Chị Bình", "Anh An", "Anh An"], entries.Select(e => e.SenderName));
            Assert.All(entries, e => Assert.Equal(VietnameseTextFolder.ExtractInitials(e.SenderName), e.AvatarInitials));
            Assert.Equal([false, true, true, false, true], entries.Select(e => e.ShowAvatar));
        }
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Thành viên")]
    [InlineData(AppLocale.English, "Member")]
    public async Task EmptySenderName_ShowsLocalizedMember(AppLocale locale, string expected)
    {
        ChatMessageItem message = Incoming(1, s_senderA, "Anh An", 0);
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(message, ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Loc.Locale = locale;
            ConversationRoomItem room = GroupConversationMapperTests.GroupRoom() with { RoomId = s_room };
            ChannelMessageSnapshot snapshot = new(
                Guid.NewGuid(), s_room, 2, MessageDirection.Inbound, Guid.Empty, Guid.Empty, "hi", Guid.Empty, string.Empty, string.Empty, 0,
                DeliveryState.Sent, s_base.AddSeconds(5).ToUnixTimeMilliseconds(), Guid.Empty, false, Reaction.None, Reaction.None, "provider-c", string.Empty);
            h.Raise(OmnichannelModelMapper.MapMessage(snapshot, room, Guid.NewGuid(), "Tôi", new Dictionary<Guid, string>(), h.Loc));

            MessageEntryViewModel entry = h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();

            Assert.Equal(expected, entry.SenderName);
        }
    }

    [Fact]
    public async Task ZaloGroupRoom_OffersReactionAndRecallForOwnMessage_LikeDirect()
    {
        ChatMessageItem own = ChannelRecallMenuTimelineTests.Own();
        ChannelRecallMenuTimelineTests.Harness direct = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(own, ChannelKind.ZaloPersonal).ConfigureAwait(true);
        await using (direct.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel control = direct.Entry();
            Assert.True(control.CanRecallMessage);
            Assert.True(control.HasReactionPicker);
            Assert.True(control.IsReactionPickerEnabled);
        }

        ChannelRecallMenuTimelineTests.Harness group = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(own, ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (group.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = group.Entry();
            Assert.True(entry.CanRecallMessage);
            Assert.True(entry.HasReactionPicker);
            Assert.True(entry.IsReactionPickerEnabled);
        }
    }

    [Fact]
    public async Task FacebookGroupRoom_OffersNeitherReactionNorRecall()
    {
        ChannelRecallMenuTimelineTests.Harness group = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.FacebookPage, group: true).ConfigureAwait(true);
        await using (group.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = group.Entry();
            Assert.False(entry.CanRecallMessage);
            Assert.False(entry.HasReactionPicker);
            Assert.False(entry.IsReactionPickerEnabled);
        }
    }

    [Fact]
    public async Task GroupRoom_MissedCallBody_StillRendersAsLocalizedPlaceholder()
    {
        ChatMessageItem message = Incoming(1, s_senderA, "Anh An", 0) with { Body = "[call.missed]" };
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(message, ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();

            Assert.True(entry.IsPlaceholderBody);
            Assert.Equal(h.Loc.Get("ChannelBodyCallMissed"), entry.Model.Content.ShownBody);
        }
    }

    internal static ChatMessageItem Incoming(long seq, Guid sender, string name, int offsetSeconds)
        => new()
        {
            MessageId = Guid.Parse(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-00000000f5{seq:x2}")),
            RoomId = s_room,
            RoomSeq = seq,
            SenderId = sender,
            SenderName = name,
            IsMine = false,
            IsFromCustomer = true,
            Body = "xin chào",
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = s_base.AddSeconds(offsetSeconds),
        };
}
