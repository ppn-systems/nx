// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.Showcase.Fakes;

using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>A change to one message replaces only the rows that look different.</summary>
public sealed class TimelineRowReuseTests
{
    private const int MessageCount = 500;

    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000d100");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000d101");
    private static readonly DateTimeOffset s_start = new(2026, 12, 17, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task NewMessage_ReplacesOnlyTheNeighbour_AndAddsOneRow()
    {
        Harness h = await Harness.CreateAsync([.. Enumerable.Range(1, MessageCount).Select(static i => Msg(i))]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            TimelineEntryViewModel[] before = [.. h.Vm.MessageTimeline.TimelineEntries];
            List<NotifyCollectionChangedAction> actions = [];
            h.Vm.MessageTimeline.TimelineEntries.CollectionChanged += (_, e) => actions.Add(e.Action);

            h.Raise(Msg(MessageCount + 1));

            TimelineEntryViewModel[] after = [.. h.Vm.MessageTimeline.TimelineEntries];
            Assert.Equal(before.Length + 1, after.Length);
            int neighbour = before.Length - 1;
            Assert.All(Enumerable.Range(0, neighbour), i => Assert.Same(before[i], after[i]));
            Assert.NotSame(before[neighbour], after[neighbour]);
            Assert.True(((MessageEntryViewModel)before[neighbour]).ShowAvatar);
            Assert.False(((MessageEntryViewModel)after[neighbour]).ShowAvatar);
            Assert.Equal(Msg(MessageCount + 1).MessageId, ((MessageEntryViewModel)after[^1]).MessageId);
            Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, actions);
        }
    }

    [Fact]
    public async Task Reaction_ReplacesOneRow()
    {
        Harness h = await Harness.CreateAsync([.. Enumerable.Range(1, MessageCount).Select(static i => Msg(i))]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Session.ToggleReactionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.Ok, [new ReactionSummaryItem("👍", 1, true)])));
            TimelineEntryViewModel[] before = [.. h.Vm.MessageTimeline.TimelineEntries];
            MessageEntryViewModel target = h.Row(250);
            List<NotifyCollectionChangedAction> actions = [];
            h.Vm.MessageTimeline.TimelineEntries.CollectionChanged += (_, e) => actions.Add(e.Action);

            target.QuickReactCommand.Execute("👍");

            TimelineEntryViewModel[] after = [.. h.Vm.MessageTimeline.TimelineEntries];
            Assert.Equal(before.Length, after.Length);
            TimelineEntryViewModel changed = Assert.Single(before.Except(after));
            Assert.Same(target, changed);
            Assert.True(h.Row(250).HasReactions);
            Assert.Equal([NotifyCollectionChangedAction.Replace], actions);
        }
    }

    [Fact]
    public async Task RunningVideoDownload_KeepsItsState_WhenAMessageArrives()
    {
        ChatMessageItem video = Msg(1) with { Attachment = ChatAttachmentPreview.Create(Guid.NewGuid(), "clip.mp4", "video/mp4", 2048) };
        IVideoPlaybackService playback = Substitute.For<IVideoPlaybackService>();
        _ = playback.OpenAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
        Harness h = await Harness.CreateAsync([video], playback).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            TaskCompletionSource<byte[]?> download = new();
            _ = h.Session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(download.Task);
            MessageEntryViewModel before = h.Row(1);
            Task open = before.PrimaryAttachmentCardActionCommand.ExecuteAsync(null);

            // The arrival changes the grouping of the video's row, so the row itself is replaced.
            h.Raise(Msg(2));

            MessageEntryViewModel after = h.Row(1);
            Assert.NotSame(before, after);
            Assert.Same(before.Card, after.Card);
            Assert.True(after.Card!.IsVideoOpening);
            Assert.Equal(new LocalizationService().Get("AttachmentVideoOpening"), after.AttachmentStorageStatusText);

            download.SetResult([1, 2, 3]);
            await open.ConfigureAwait(true);

            Assert.False(after.Card.IsVideoOpening);
            _ = await playback.Received(1).OpenAsync(video.Attachment!.ObjectId, "clip.mp4", Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData("YT", 'Y')]
    [InlineData("YTY", 'T')]
    public async Task EarlierDayFurtherDown_GetsItsOwnSeparator(string loaded, char arriving)
    {
        ChatMessageItem[] messages = [.. loaded.Select(static (day, i) => OnDay(i + 1, day))];
        Harness h = await Harness.CreateAsync(messages).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            string days = loaded + arriving;
            h.Raise(OnDay(days.Length, arriving));
            AssertRows(h, days);

            // The rebuild after the colliding one must still find every row.
            h.Raise(OnDay(days.Length + 1, days[^1]));
            AssertRows(h, days + days[^1]);
        }
    }

    [Fact]
    public void UpdateTo_RepeatedKey_EndsEqualToTheTarget()
    {
        ObservableRangeList<string> list = [];
        list.ReplaceAll(["a1", "b1", "a2"]);

        list.UpdateTo(["a1", "b1", "a2", "c1"], static item => item[0]);
        Assert.Equal(["a1", "b1", "a2", "c1"], list);

        list.UpdateTo(["a2", "a1", "a3"], static item => item[0]);
        Assert.Equal(["a2", "a1", "a3"], list);
    }

    // One separator wherever the day differs from the row above, each a row of its own.
    private static void AssertRows(Harness h, string days)
    {
        TimelineEntryViewModel[] rows = [.. h.Vm.MessageTimeline.TimelineEntries.Where(static r => r is DateSeparatorEntryViewModel or MessageEntryViewModel)];
        Assert.Equal(rows.Length, rows.Distinct().Count());

        List<string> expected = [];
        for (int i = 0; i < days.Length; i++)
        {
            if (i == 0 || days[i] != days[i - 1])
            {
                expected.Add("day " + days[i]);
            }

            expected.Add("m" + (i + 1));
        }

        string today = ((DateSeparatorEntryViewModel)rows.Last(static r => r is DateSeparatorEntryViewModel)).Label;
        string todayLabel = RelativeTimeFormatter.FormatDateHeader(s_start, s_start.AddHours(3), new LocalizationService());
        Assert.Equal(days[^1] == 'T', today == todayLabel);
        Assert.Equal(
            expected,
            rows.Select(r => r is DateSeparatorEntryViewModel separator
                ? "day " + (separator.Label == todayLabel ? 'T' : 'Y')
                : ((MessageEntryViewModel)r).Message.Body));
    }

    private static ChatMessageItem OnDay(int seq, char day)
        => Msg(seq) with { CreatedAtUtc = s_start.AddDays(day == 'T' ? 0 : -1).AddSeconds(seq * 10) };

    private static ChatMessageItem Msg(long seq)
        => new()
        {
            MessageId = Guid.Parse($"01930000-0000-7000-8000-{seq:x12}"),
            RoomId = s_room,
            RoomSeq = seq,
            SenderId = s_peer,
            SenderName = "Peer",
            Body = "m" + seq,
            CreatedAtUtc = s_start.AddSeconds(seq * 10),
        };

    private sealed class Harness
    {
        private Harness(IWorkspaceSession session, WorkspaceViewModel vm)
        {
            this.Session = session;
            this.Vm = vm;
        }

        public IWorkspaceSession Session { get; }

        public WorkspaceViewModel Vm { get; }

        public void Raise(ChatMessageItem message) => this.Session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(message);

        public MessageEntryViewModel Row(long seq)
            => this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == Msg(seq).MessageId);

        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The test disposes the view model the harness returns.")]
        public static async Task<Harness> CreateAsync(IReadOnlyList<ChatMessageItem> messages, IVideoPlaybackService? playback = null)
        {
            IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
            _ = session.Account.Returns(new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
                OrganizationName = "Organization",
                OrganizationSlug = "organization",
                MemberId = s_me,
                DisplayName = "Tôi",
            });
            ConversationRoomItem room = new()
            {
                RoomId = s_room,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh",
                LastSeq = messages.Count,
                LastReadSeq = messages.Count,
                LastActivityAtUtc = s_start,
            };
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
            _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult(messages));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), new FakeTimeProvider(s_start.AddHours(3)), videoPlayback: playback);
            await vm.InitializeAsync().ConfigureAwait(true);
            return new Harness(session, vm);
        }
    }
}
