// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.History;

/// <summary>Ordering and state rules for older history rows (non-positive sequences) in the room cache, timeline and local store.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class RoomStatePrependedRowsTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f601");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000f602");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 13, 30, 0, TimeSpan.Zero);

    [Fact]
    public void NegativeSeqPush_IsInsertedBeforeEverySequencedRow_NotAppended()
    {
        CacheHandle cache = CacheHandle.Create(Msg(1), Msg(2), Msg(3));

        _ = cache.Append(Msg(-1));

        Assert.Equal([-1L, 1L, 2L, 3L], cache.Seqs());
    }

    [Theory]
    [InlineData(-1L, -2L)]
    [InlineData(-2L, -1L)]
    public void TwoPrependedRows_InAnyArrivalOrder_EndUpAscending(long first, long second)
    {
        CacheHandle cache = CacheHandle.Create(Msg(1), Msg(2), Msg(3));

        _ = cache.Append(Msg(first));
        _ = cache.Append(Msg(second));

        Assert.Equal([-2L, -1L, 1L, 2L, 3L], cache.Seqs());
    }

    [Fact]
    public void ZeroSeqOwnSend_StillAppendsAtTheEnd()
    {
        CacheHandle cache = CacheHandle.Create(Msg(-1), Msg(1), Msg(2));

        _ = cache.Append(Msg(0, mine: true));

        Assert.Equal([-1L, 1L, 2L, 0L], cache.Seqs());
    }

    [Fact]
    public void NegativeSeqPush_RaisesNoUnreadMentionOrNotificationCandidate_AndKeepsLastSeqReadSeqAndPreview()
    {
        CacheHandle cache = CacheHandle.Create(Msg(1), Msg(2), Msg(3));
        ConversationRoomItem before = cache.Room();

        // ModSeq equal to RoomSeq is the "creation state" that would count a positive row as new.
        (bool isNew, _, _) = cache.Append(Msg(-1) with { ModSeq = -1, MentionsMe = true });

        Assert.False(isNew);
        AssertRoomStateUnchanged(before, cache.Room());
    }

    [Fact]
    public void AnOlderPageWithTheOriginalOfAKeptMessage_ShowsItOnce()
    {
        CacheHandle cache = CacheHandle.Create(Msg(3));
        Guid clientMessageId = Guid.CreateVersion7();
        cache.Keep(new OutgoingMessage(s_room, clientMessageId, "giữ"), Msg(0, mine: true) with { DeliveryState = MessageDeliveryState.NotConfirmed });

        Assert.True(cache.Prepend(Msg(1, mine: true) with { ClientMessageId = clientMessageId }));

        Assert.Equal([1L, 3L], cache.Seqs());
        Assert.False(cache.IsKept(clientMessageId));
    }

    [Fact]
    public void PrependOlderMessages_MergesByMessageId_AndLeavesRoomStateUntouched()
    {
        CacheHandle cache = CacheHandle.Create(Msg(1), Msg(2), Msg(3));
        ConversationRoomItem before = cache.Room();

        bool added = cache.Prepend(Msg(-2), Msg(-1), Msg(2));

        Assert.True(added);
        Assert.Equal([-2L, -1L, 1L, 2L, 3L], cache.Seqs());
        AssertRoomStateUnchanged(before, cache.Room());
        Assert.False(cache.Prepend(Msg(-2), Msg(-1)));
        Assert.Equal([-2L, -1L, 1L, 2L, 3L], cache.Seqs());
        Assert.False(cache.Prepend());
    }

    [Fact]
    public void PushOfAlreadyPrependedRow_IsReplacedNotDuplicated()
    {
        CacheHandle cache = CacheHandle.Create(Msg(1), Msg(2));
        _ = cache.Prepend(Msg(-1));

        _ = cache.Append(Msg(-1) with { Body = "edited" });

        Assert.Equal([-1L, 1L, 2L], cache.Seqs());
        Assert.Equal("edited", cache.Messages()[0].Body);
    }

    [Fact]
    public async Task NegativeSeqPushWhileAtBottom_DoesNotScrollToBottom_AndDoesNotBumpTheFloatingCount()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.UpdateScrollAtBottom(true);
            int bottom = 0;
            List<Guid> anchors = [];
            h.Vm.MessageTimeline.ScrollToBottomRequested += () => bottom++;
            h.Vm.MessageTimeline.ScrollToEntryRequested += e => anchors.Add(((MessageEntryViewModel)e).MessageId);

            h.Raise(Peer(-1));

            Assert.Equal(0, bottom);
            Assert.Equal(0, h.Vm.MessageTimeline.FloatingNewMessageCount);
            Assert.Equal([ChannelRecallMenuTimelineTests.Own().MessageId], anchors);
            Assert.Equal(Peer(-1).MessageId, h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First().MessageId);
        }
    }

    [Fact]
    public async Task ReplacingACachedNegativeSeqRow_RaisesNoScrollRequest()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.UpdateScrollAtBottom(true);
            h.Raise(Peer(-1));
            int scrolls = 0;
            h.Vm.MessageTimeline.ScrollToBottomRequested += () => scrolls++;
            h.Vm.MessageTimeline.ScrollToEntryRequested += _ => scrolls++;

            h.Raise(Peer(-1) with { Body = "edited" });

            Assert.Equal(0, scrolls);
            Assert.Equal(0, h.Vm.MessageTimeline.FloatingNewMessageCount);
        }
    }

    [Fact]
    public async Task NegativeSeqPushWhileScrolledUp_DoesNotBumpTheFloatingCount()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.UpdateScrollAtBottom(false);

            h.Raise(Peer(-1));

            Assert.Equal(0, h.Vm.MessageTimeline.FloatingNewMessageCount);
            Assert.Equal(0, h.Vm.ConversationList.Conversations.Single().UnreadCount);
        }
    }

    [Fact]
    public async Task LocalStore_OrdersNegativeSeqAscending_AndHighestSeqIgnoresThem()
    {
        DiskLocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        await using (store.ConfigureAwait(true))
        {
            await this.CheckStoreAsync(store).ConfigureAwait(true);
        }
    }

    private async Task CheckStoreAsync(DiskLocalWorkspaceStore store)
    {
        await store.UpsertMessagesAsync(s_room, [Stored(-2), Stored(-1)], CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(-1L, await store.GetHighestRoomSeqAsync(s_room, CancellationToken.None).ConfigureAwait(true));

        await store.UpsertMessagesAsync(s_room, [Stored(2), Stored(1)], CancellationToken.None).ConfigureAwait(true);

        IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(s_room, 50, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal([-2L, -1L, 1L, 2L], loaded.Select(static m => m.RoomSeq));
        Assert.Equal(2L, await store.GetHighestRoomSeqAsync(s_room, CancellationToken.None).ConfigureAwait(true));
    }

    private static void AssertRoomStateUnchanged(ConversationRoomItem before, ConversationRoomItem after)
    {
        Assert.Equal(before.LastSeq, after.LastSeq);
        Assert.Equal(before.LastReadSeq, after.LastReadSeq);
        Assert.Equal(before.UnreadCount, after.UnreadCount);
        Assert.Equal(before.MentionCount, after.MentionCount);
        Assert.Equal(before.LastMessagePreview, after.LastMessagePreview);
        Assert.Equal(before.LastActivityAtUtc, after.LastActivityAtUtc);
    }

    // The paging of older history follows no load, so the cache itself turns the cleared rows away.
    [Fact]
    public void AnOlderPageAskedForBeforeAClear_BringsNothingClearedBack()
    {
        CacheHandle cache = CacheHandle.Create(Msg(4));
        cache.ClearUpTo(2);

        _ = cache.Prepend(Msg(1), Msg(2), Msg(3));

        Assert.Equal([3L, 4L], cache.Seqs());
    }

    // A question asked earlier can be confirmed after a later one.
    [Fact]
    public void AnEarlierClear_DoesNotLowerALaterOne()
    {
        CacheHandle cache = CacheHandle.Create(Msg(5));
        cache.ClearUpTo(3);
        cache.ClearUpTo(2);

        _ = cache.Prepend(Msg(3), Msg(4));

        Assert.Equal([4L, 5L], cache.Seqs());
    }

    // What was known about the history that is gone says nothing about what is left.
    [Fact]
    public void AClear_ForgetsWhatWasKnownAboutTheHistory()
    {
        CacheHandle cache = CacheHandle.Create(Msg(4));
        cache.ReachStart();
        Assert.True(cache.KnowsHistory());

        cache.ClearUpTo(4);

        Assert.False(cache.KnowsHistory());
    }

    private static StoredMessage Stored(long seq) => new(Msg(seq), 0);

    private static ChatMessageItem Peer(long seq)
        => Msg(seq) with { RoomId = ChannelRecallMenuTimelineTests.Own().RoomId, SenderId = s_peer, IsMine = false, SenderName = "Khách" };

    private static ChatMessageItem Msg(long seq, bool mine = false)
        => new()
        {
            MessageId = Guid.Parse($"01930000-0000-7000-8000-{seq + 1000:x12}"),
            RoomId = s_room,
            RoomSeq = seq,
            SenderId = mine ? Guid.Empty : s_peer,
            SenderName = mine ? "Tôi" : "Khách",
            IsMine = mine,
            ClientMessageId = mine ? Guid.CreateVersion7() : Guid.Empty,
            Body = "m" + seq,
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = s_now.AddMinutes(seq),
        };

    /// <summary>The cache is internal to the view-model assembly, so tests reach it by reflection (as the mute tests do).</summary>
    private sealed class CacheHandle
    {
        private static readonly Type s_type = typeof(WorkspaceViewModel).Assembly.GetType("Nx.UI.ViewModels.Workspace.State.RoomStateCache", throwOnError: true)!;
        private readonly object _cache = Activator.CreateInstance(s_type, nonPublic: true)!;
        private readonly LocalizationService _loc = new();

        public static CacheHandle Create(params ChatMessageItem[] messages)
        {
            CacheHandle handle = new();
            ConversationRoomItem room = new()
            {
                RoomId = s_room,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = ChannelKind.ZaloPersonal,
                IsGroup = true,
                Title = "Nhóm",
                LastSeq = 3,
                LastReadSeq = 3,
                UnreadCount = 0,
                MentionCount = 0,
                LastMessagePreview = "m3",
                LastActivityAtUtc = s_now.AddMinutes(3),
            };
            _ = s_type.GetMethod("ReplaceMetadata")!.Invoke(handle._cache, [new List<ConversationRoomItem> { room }, new List<QuickReplyTemplate>()]);
            _ = s_type.GetMethod("SetRoomMessages")!.Invoke(handle._cache, [s_room, messages.ToList()]);
            return handle;
        }

        public void Keep(OutgoingMessage message, ChatMessageItem result)
        {
            ChatMessageItem row = (ChatMessageItem)s_type.GetMethod("Settle")!.Invoke(_cache, [message, result])!;
            _ = this.Append(row);
        }

        public bool IsKept(Guid clientMessageId) => (bool)s_type.GetMethod("IsKept")!.Invoke(_cache, [clientMessageId])!;

        public ConversationRoomItem Room() => (ConversationRoomItem)s_type.GetMethod("FindRoom")!.Invoke(_cache, [s_room])!;

        public (bool IsNew, string Title, bool Suppressed) Append(ChatMessageItem message)
            => ((bool, string, bool))s_type.GetMethod("AppendOrReplaceMessage")!.Invoke(_cache, [s_room, message, Guid.Empty, false, _loc])!;

        public bool Prepend(params ChatMessageItem[] older)
            => (bool)s_type.GetMethod("PrependOlderMessages")!.Invoke(_cache, [s_room, older.ToList()])!;

        public IReadOnlyList<ChatMessageItem> Messages()
        {
            object?[] args = [s_room, null];
            _ = (bool)s_type.GetMethod("TryGetRoomMessages")!.Invoke(_cache, args)!;
            return (List<ChatMessageItem>)args[1]!;
        }

        public void ClearUpTo(long seq) => _ = s_type.GetMethod("ClearUpTo")!.Invoke(_cache, [s_room, seq]);

        public void ReachStart() => _ = s_type.GetMethod("ReachStart")!.Invoke(_cache, [s_room]);

        public bool KnowsHistory() => s_type.GetMethod("FindCoverage")!.Invoke(_cache, [s_room]) is not null;

        public IReadOnlyList<long> Seqs() => [.. this.Messages().Select(static m => m.RoomSeq)];
    }
}
