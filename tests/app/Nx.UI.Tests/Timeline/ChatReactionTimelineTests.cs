// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Internal-chat reactions in the timeline: picker eligibility, chips, "mine" derivation and the unread/notification guard.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class ChatReactionTimelineTests
{
    private const string Like = "\U0001F44D";
    private const string Heart = "\u2764\uFE0F";

    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000d100");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000d101");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 13, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task InternalRoomSequencedMessage_OffersSixChoicePickerAndHidesQuickReact()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = h.Entry(2);

            Assert.True(entry.HasReactionPicker);
            Assert.False(entry.ShowQuickReact);
            Assert.Equal(6, entry.ReactionChoices.Count);
            Assert.True(ReactionEmoji.Allowed.SequenceEqual(entry.ReactionChoices.Select(static c => c.Emoji)));
        }
    }

    [Fact]
    public async Task ChipToggle_InMemberRoom_CanExecute()
    {
        ChatMessageItem withChips = Msg(2) with { Reactions = [new ReactionSummaryItem(Like, 2, false)] };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), withChips]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Entry(2).Reactions[0].ToggleCommand.CanExecute(null));
        }
    }

    [Fact]
    public async Task OverseeReadOnlyRoom_ShowsChips_ButNoPicker_AndChipToggleCannotExecute()
    {
        ChatMessageItem withChips = Msg(2) with { Reactions = [new ReactionSummaryItem(Like, 2, false)] };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), withChips], oversee: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = h.Entry(2);

            _ = Assert.Single(entry.Reactions);
            Assert.Equal(2, entry.Reactions[0].Count);
            Assert.False(entry.HasReactionPicker);
            Assert.False(entry.Reactions[0].ToggleCommand.CanExecute(null));
        }
    }

    [Fact]
    public async Task InternalRoomRecalledSystemOrNoteMessage_HasNoPicker()
    {
        ChatMessageItem recalled = Msg(2) with { IsRecalled = true, Body = string.Empty };
        ChatMessageItem system = Msg(3) with { IsSystem = true };
        ChatMessageItem note = Msg(4) with { IsInternalNote = true };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), recalled, system, note]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Entry(1).HasReactionPicker);
            Assert.False(h.Entry(2).HasReactionPicker);
            Assert.All(
                h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Where(m => m.MessageId == system.MessageId || m.MessageId == note.MessageId),
                static m => Assert.False(m.HasReactionPicker));
        }
    }

    [Fact]
    public async Task ChipsRenderCountAndMineFlagFromSnapshot()
    {
        ChatMessageItem withChips = Msg(2) with { Reactions = [new ReactionSummaryItem(Like, 2, true), new ReactionSummaryItem(Heart, 1, false)] };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), withChips]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            IReadOnlyList<ReactionChipViewModel> chips = h.Entry(2).Reactions;

            Assert.Equal(2, chips.Count);
            Assert.Equal((Like, 2, true), (chips[0].Emoji, chips[0].Count, chips[0].ReactedByMe));
            Assert.Equal((Heart, 1, false), (chips[1].Emoji, chips[1].Count, chips[1].ReactedByMe));
        }
    }

    [Fact]
    public void PushSnapshotWithOwnMemberIdInReactorIds_MarksChipMine()
    {
        ChatMessageSnapshot snapshot = Snapshot(5, [new ChatReactionSnapshot(Like, 2, false, [s_peer, s_me]), new ChatReactionSnapshot(Heart, 1, false, [s_peer])]);

        ChatMessageItem mapped = WorkspaceModelMapper.MapMessage(snapshot, s_me, "Tôi", new LocalizationService());

        Assert.True(mapped.Reactions[0].ReactedByMe);
        Assert.False(mapped.Reactions[1].ReactedByMe);
        Assert.Equal([s_peer, s_me], mapped.Reactions[0].ReactorIds);
    }

    [Fact]
    public async Task PushSnapshotWithMoreThanVisibleReactorsAndPreviousMine_KeepsMine()
    {
        Guid[] hundred = [.. Enumerable.Range(0, 100).Select(static i => Guid.Parse($"01930000-0000-7000-8000-{i + 1000:x12}"))];
        ChatMessageItem previous = Msg(4) with { Reactions = [new ReactionSummaryItem(Like, 150, true) { ReactorIds = hundred }], ModSeq = 5 };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), Msg(2), Msg(3), previous]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(4) with { Reactions = [new ReactionSummaryItem(Like, 151, false) { ReactorIds = hundred }], ModSeq = 9 });

            ReactionChipViewModel chip = Assert.Single(h.Entry(4).Reactions);
            Assert.Equal(151, chip.Count);
            Assert.True(chip.ReactedByMe);
        }
    }

    [Fact]
    public async Task ReactionPushOfUnknownOlderMessage_DoesNotChangeUnreadOrRaiseNotification()
    {
        Harness h = await Harness.CreateAsync(messages: [Msg(8), Msg(9)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.Equal(0, h.Vm.ConversationList.Conversations.Single().UnreadCount);

            h.Raise(Msg(2) with { Reactions = [new ReactionSummaryItem(Like, 1, false)], ModSeq = 12 });

            Assert.Equal(0, h.Vm.ConversationList.Conversations.Single().UnreadCount);
            Assert.Empty(h.Notifications);
        }
    }

    [Fact]
    public async Task GenuinelyNewMessage_StillIncrementsUnreadAndNotifies()
    {
        Harness h = await Harness.CreateAsync(messages: [Msg(8), Msg(9)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(10));

            Assert.Equal(1, h.Vm.ConversationList.Conversations.Single().UnreadCount);
            _ = Assert.Single(h.Notifications);
        }
    }

    [Fact]
    public async Task OutOfOrderGenuinelyNewMessage_BelowHeadWithCreationModSeq_StillCountsAsNew()
    {
        Harness h = await Harness.CreateAsync(messages: [Msg(8), Msg(9)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            // Older RoomSeq than the head, but never mutated (ModSeq == RoomSeq): delivered late, still new.
            h.Raise(Msg(5) with { ModSeq = 5 });

            Assert.Equal(1, h.Vm.ConversationList.Conversations.Single().UnreadCount);
            _ = Assert.Single(h.Notifications);
        }
    }

    [Fact]
    public async Task StaleReactionPushWithLowerModSeq_DoesNotOverwriteNewerSnapshot()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(3) with { Reactions = [new ReactionSummaryItem(Heart, 2, false)], ModSeq = 9 });
            h.Raise(Msg(3) with { Reactions = [new ReactionSummaryItem(Like, 1, false)], ModSeq = 6 });

            ReactionChipViewModel chip = Assert.Single(h.Entry(3).Reactions);
            Assert.Equal(Heart, chip.Emoji);
            Assert.Equal(2, chip.Count);
        }
    }

    [Fact]
    public async Task RecalledSnapshot_ClearsChips()
    {
        ChatMessageItem withChips = Msg(2) with { Reactions = [new ReactionSummaryItem(Like, 1, false)], ModSeq = 3 };
        Harness h = await Harness.CreateAsync(messages: [Msg(1), withChips]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Entry(2).HasReactions);

            h.Raise(Msg(2) with { Body = string.Empty, IsRecalled = true, Reactions = [], ModSeq = 7 });

            MessageEntryViewModel entry = h.Entry(2);
            Assert.True(entry.IsRecalled);
            Assert.False(entry.HasReactions);
            Assert.False(entry.HasReactionPicker);
        }
    }

    [Fact]
    public void AllowlistGlyphs_EqualReactionCatalogChoicesInOrder()
        => Assert.True(ReactionEmoji.Allowed.SequenceEqual(ReactionCatalog.Choices.Select(static c => c.Emoji)));

    private static ChatMessageSnapshot Snapshot(long seq, IReadOnlyList<ChatReactionSnapshot> reactions)
        => new(
            Guid.Parse($"01930000-0000-7000-8000-{seq:x12}"),
            s_room,
            seq,
            seq + 1,
            s_peer,
            Guid.Empty,
            MessageKind.User,
            Guid.Empty,
            "hello",
            [],
            false,
            1_700_000_000_000,
            0,
            false,
            Reactions: reactions);

    private static ChatMessageItem Msg(long seq, string? body = null, bool isMine = false)
        => new()
        {
            MessageId = Guid.Parse($"01930000-0000-7000-8000-{seq:x12}"),
            RoomId = s_room,
            RoomSeq = seq,
            SenderId = isMine ? s_me : s_peer,
            SenderName = isMine ? "Tôi" : "Peer",
            IsMine = isMine,
            Body = body ?? ("m" + seq),
            DeliveryState = MessageDeliveryState.Seen,
            CreatedAtUtc = s_now.AddMinutes(seq - 10),
        };

    private sealed class Harness
    {
        private readonly Action<ChatMessageItem> _raise;

        private Harness(WorkspaceViewModel vm, List<(Guid Room, string Title, string Sender)> notifications, Action<ChatMessageItem> raise)
        {
            this.Vm = vm;
            this.Notifications = notifications;
            _raise = raise;
        }

        public WorkspaceViewModel Vm { get; }

        public List<(Guid Room, string Title, string Sender)> Notifications { get; }

        public void Raise(ChatMessageItem message) => _raise(message);

        public MessageEntryViewModel Entry(long seq)
        {
            Guid id = Msg(seq).MessageId;
            return this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == id);
        }

        public static async Task<Harness> CreateAsync(IReadOnlyList<ChatMessageItem>? messages = null, bool oversee = false)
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
            IReadOnlyList<ChatMessageItem> initial = messages ?? [Msg(1), Msg(2), Msg(3), Msg(4)];
            long head = initial.Max(static m => m.RoomSeq);
            ConversationRoomItem room = new()
            {
                RoomId = s_room,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.Direct,
                Title = "kênh",
                MyRole = RoomMemberRole.Member,
                IsOverseeReadOnly = oversee,
                LastSeq = head,
                LastReadSeq = head,
                LastActivityAtUtc = s_now,
            };
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
            _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult(initial));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            List<(Guid Room, string Title, string Sender)> notifications = [];
            WorkspaceViewModel vm = new(
                session,
                new SynchronousUIDispatcher(),
                new LocalizationService(),
                new InMemoryFilePickerService(),
                new FakeTimeProvider(s_now),
                onIncomingNotificationCandidate: message => notifications.Add((message.RoomId, message.RoomTitle, message.SenderName)));
            await vm.InitializeAsync().ConfigureAwait(true);
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            return new Harness(vm, notifications, m => session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(m));
        }
    }
}
