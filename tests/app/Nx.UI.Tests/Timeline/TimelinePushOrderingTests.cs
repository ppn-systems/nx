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
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Pins that the in-memory timeline tolerates timeline pushes arriving out of <c>RoomSeq</c> order.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class TimelinePushOrderingTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000e100");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000e101");
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 13, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task PushSeq6ThenSeq5_TimelineShowsSeq5BeforeSeq6()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(6));
            h.Raise(Msg(5));

            Assert.Equal(["m1", "m2", "m3", "m4", "m5", "m6"], h.Bodies());
        }
    }

    [Fact]
    public async Task PushSeq6ThenSeq5_RoomPreviewStaysOnSeq6()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(6));
            h.Raise(Msg(5));

            Assert.Equal("m6", h.Vm.ConversationList.Conversations.Single().PreviewText);
        }
    }

    [Fact]
    public async Task PushSeq6ThenSeq5_UnreadCountIsTwo_LastSeqIsSix()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(6));
            h.Raise(Msg(5));

            Assert.Equal(2, h.Vm.ConversationList.Conversations.Single().UnreadCount);

            // Marking the room read reports the room's LastSeq to the session.
            await h.Vm.MessageTimeline.ScrollToBottomCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = await h.Session.Received(1).MarkReadAsync(s_room, 6, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AckForSeq5AfterPushOfSeq6_IsPlacedBeforeSeq6()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Session.SendMessageAsync(
                    s_room,
                    Arg.Any<Guid>(),
                    Arg.Any<string>(),
                    Arg.Any<QuoteReplyPreview?>(),
                    Arg.Any<bool>(),
                    Arg.Any<IReadOnlyList<Guid>>(),
                    Arg.Any<bool>(),
                    Arg.Any<IReadOnlyList<ChannelMentionWire>>(),
                    Arg.Any<CancellationToken>())
                .Returns(ci => Task.FromResult(Msg(5, "mine", isMine: true, clientMessageId: ci.ArgAt<Guid>(1))));
            h.Raise(Msg(6));

            h.Vm.MessageComposer.ComposerText = "mine";
            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(["m1", "m2", "m3", "m4", "mine", "m6"], h.Bodies());
        }
    }

    [Fact]
    public async Task PinRepublishOfOlderMessage_DoesNotBumpUnreadOrOverwritePreview()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(5));
            h.Raise(Msg(6));
            Assert.Equal(2, h.Vm.ConversationList.Conversations.Single().UnreadCount);

            h.Raise(Msg(3));

            ConversationListItemViewModel item = h.Vm.ConversationList.Conversations.Single();
            Assert.Equal(2, item.UnreadCount);
            Assert.Equal("m6", item.PreviewText);
            Assert.Equal(6, h.Bodies().Count);
        }
    }

    [Fact]
    public async Task UnsequencedFailedMessage_KeepsArrivalOrder_WhenLaterPushArrives()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            ChatMessageItem failed = Msg(0, "failed", isMine: true) with { DeliveryState = MessageDeliveryState.Failed };
            h.Raise(failed);
            h.Raise(Msg(7));
            h.Raise(Msg(6));

            Assert.Equal(["m1", "m2", "m3", "m4", "failed", "m6", "m7"], h.Bodies());
        }
    }

    [Fact]
    public async Task SameSeqRedelivery_ReplacesInPlace_NoDuplicate()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(5));
            h.Raise(Msg(5, "m5-again"));

            Assert.Equal(["m1", "m2", "m3", "m4", "m5-again"], h.Bodies());
        }
    }

    private static ChatMessageItem Msg(
        long seq,
        string? body = null,
        bool isMine = false,
        Guid clientMessageId = default)
        => new()
        {
            MessageId = seq == 0 ? Guid.Parse("01930000-0000-7000-8000-00000000ffff") : Guid.Parse($"01930000-0000-7000-8000-{seq:x12}"),
            RoomId = s_room,
            RoomSeq = seq,
            ClientMessageId = clientMessageId,
            SenderId = isMine ? s_me : s_peer,
            SenderName = isMine ? "Tôi" : "Peer",
            IsMine = isMine,
            Body = body ?? ("m" + seq),
            CreatedAtUtc = s_now.AddMinutes(seq),
        };

    private sealed class Harness
    {
        private readonly Action<ChatMessageItem> _raise;

        private Harness(IWorkspaceSession session, WorkspaceViewModel vm, Action<ChatMessageItem> raise)
        {
            this.Session = session;
            this.Vm = vm;
            _raise = raise;
        }

        public IWorkspaceSession Session { get; }

        public WorkspaceViewModel Vm { get; }

        public void Raise(ChatMessageItem message) => _raise(message);

        public List<string> Bodies()
            => [.. this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(static m => m.Model.Content.ShownBody)];

        public static async Task<Harness> CreateAsync()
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
                LastSeq = 4,
                LastReadSeq = 4,
                LastActivityAtUtc = s_now,
            };
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
            _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Msg(1), Msg(2), Msg(3), Msg(4)]));

            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), new FakeTimeProvider(s_now));
            await vm.InitializeAsync().ConfigureAwait(true);
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            return new Harness(session, vm, m => session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(m));
        }
    }
}
