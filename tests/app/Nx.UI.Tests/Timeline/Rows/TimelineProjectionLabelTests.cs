// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;
using static Nx.UI.Tests.Composer.Suggestions.ComposerMentionTests;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>Locks the hoisted per-pass labels, local dates and mention names of the timeline projection (prompt 274).</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class TimelineProjectionLabelTests
{
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000a200");

    [Fact]
    public async Task OwnLastMessage_ShowsDeliveryPillLabels_SentThenSeen()
    {
        LocalizationService loc = new();
        MentionHarness sent = await MentionHarness.CreateAsync(messages: [Own(MessageDeliveryState.Sent, Now)]).ConfigureAwait(true);
        await using (sent.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = sent.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
            Assert.True(entry.HasBottomDeliveryPill);
            Assert.Equal(loc.DeliveryPillSentLabel, entry.BottomDeliveryPillText);
            Assert.Equal(loc.DeliveryPillSentLabel, entry.DeliveryTickAccessibleName);
        }

        MentionHarness seen = await MentionHarness.CreateAsync(messages: [Own(MessageDeliveryState.Seen, Now)]).ConfigureAwait(true);
        await using (seen.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = seen.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
            Assert.Equal(loc.DeliveryPillSeenLabel, entry.DeliveryTickAccessibleName);
        }
    }

    [Fact]
    public async Task RecalledMessage_ShowsTombstone()
    {
        LocalizationService loc = new();
        ChatMessageItem recalled = Peer("x", Now) with { IsRecalled = true };
        MentionHarness h = await MentionHarness.CreateAsync(messages: [recalled]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
            Assert.Equal(loc.Get("MessageRecalledTombstone"), entry.RecalledText);
        }
    }

    [Fact]
    public async Task InternalMessage_ReactionChoiceNames_FollowCatalogOrder()
    {
        LocalizationService loc = new();
        MentionHarness h = await MentionHarness.CreateAsync(messages: [Peer("hi", Now)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
            Assert.Equal(
                ReactionCatalog.Choices.Select(c => loc.Get(c.NameKey)),
                entry.ReactionChoices.Select(static c => c.AccessibleName));
        }
    }

    [Fact]
    public async Task OmnichannelMessages_HighlightSameMentionSpansInEveryMessage()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Empty);
        ChatMessageItem[] bodies =
        [
            Peer("Chào @Lan Anh và @Bình", Now) with { RoomId = ChannelVmFixture.Room, RoomSeq = 1 },
            Peer("@Bình ơi", Now.AddMinutes(1)) with { RoomId = ChannelVmFixture.Room, RoomSeq = 2 },
            Peer("cảm ơn @Lan Anh", Now.AddMinutes(2)) with { RoomId = ChannelVmFixture.Room, RoomSeq = 3 },
        ];
        _ = session.LoadMessagesAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(bodies));
        _ = session.LoadCachedMessagesAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(bodies));
        _ = session.LoadMembersAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([Member(1, "Lan Anh"), Member(2, "Bình")]));
        _ = session.LoadCachedMembersAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([Member(1, "Lan Anh"), Member(2, "Bình")]));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            List<string[]> mentions = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()
                .Select(static e => e.BodySpans.Where(static s => s.Kind == MessageTextSpanKind.Mention).Select(static s => s.Text).ToArray())];
            Assert.Equal(3, mentions.Count);
            Assert.Equal(["@Lan Anh", "@Bình"], mentions[0]);
            Assert.Equal(["@Bình"], mentions[1]);
            Assert.Equal(["@Lan Anh"], mentions[2]);
        }
    }

    [Fact]
    public async Task LocalDateGrouping_ProducesTwoSeparatorsAndOneContinuation()
    {
        DateTimeOffset noon = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        ChatMessageItem[] msgs =
        [
            Peer("a", noon) with { RoomSeq = 2 },
            Peer("b", noon.AddMinutes(1)) with { RoomSeq = 3 },
            Peer("c", noon.AddDays(3)) with { RoomSeq = 4 },
        ];
        MentionHarness h = await MentionHarness.CreateAsync(messages: msgs).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal(2, h.Vm.MessageTimeline.TimelineEntries.OfType<DateSeparatorEntryViewModel>().Count());
            MessageEntryViewModel[] entries = [.. h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            Assert.False(entries[0].ShowAvatar);
            Assert.True(entries[1].ShowAvatar);
            Assert.True(entries[2].ShowAvatar);
        }
    }

    [Fact]
    public async Task LocaleSwitch_RebuildsLabelsInNewLanguage()
    {
        LocalizationService loc = new() { Locale = AppLocale.Vietnamese };
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Empty);
        ChatMessageItem recalled = Peer("x", Now) with { RoomId = ChannelVmFixture.Room, RoomSeq = 1, IsRecalled = true };
        ChatMessageItem own = Own(MessageDeliveryState.Sent, Now.AddMinutes(1)) with { RoomId = ChannelVmFixture.Room, RoomSeq = 2 };
        _ = session.LoadMessagesAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([recalled, own]));
        _ = session.LoadCachedMessagesAsync(ChannelVmFixture.Room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([recalled, own]));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            string viTombstone = loc.Get("MessageRecalledTombstone");
            string viSent = loc.DeliveryPillSentLabel;
            MessageEntryViewModel[] before = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            Assert.Equal(viTombstone, before[0].RecalledText);
            Assert.Equal(viSent, before[1].DeliveryTickAccessibleName);

            loc.Locale = AppLocale.English;

            string enTombstone = loc.Get("MessageRecalledTombstone");
            string enSent = loc.DeliveryPillSentLabel;
            Assert.NotEqual(viTombstone, enTombstone);
            Assert.NotEqual(viSent, enSent);
            MessageEntryViewModel[] after = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            Assert.Equal(enTombstone, after[0].RecalledText);
            Assert.Equal(enSent, after[1].DeliveryTickAccessibleName);
            Assert.Equal(enSent, after[1].BottomDeliveryPillText);
        }
    }

    private static ChatMessageItem Peer(string body, DateTimeOffset at)
        => new()
        {
            MessageId = Guid.NewGuid(),
            RoomId = Room,
            RoomSeq = 2,
            SenderId = s_peer,
            SenderName = "Peer",
            Body = body,
            CreatedAtUtc = at,
        };

    private static ChatMessageItem Own(MessageDeliveryState state, DateTimeOffset at)
        => new()
        {
            MessageId = Guid.NewGuid(),
            RoomId = Room,
            RoomSeq = 2,
            SenderId = Me,
            SenderName = "Tôi",
            IsMine = true,
            Body = "mine",
            DeliveryState = state,
            CreatedAtUtc = at,
        };
}
