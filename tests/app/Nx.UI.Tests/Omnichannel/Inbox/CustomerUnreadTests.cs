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
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Inbox;

/// <summary>Only a customer's message is news in a customer conversation, to the session's room and to its row.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class CustomerUnreadTests
{
    private const long SentAtUnixMs = 1_700_000_000_000;
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_contact = Guid.Parse("01930000-0000-7000-8000-00000000a002");
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000a004");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000a003");

    public enum Author
    {
        Customer,
        Me,
        Colleague,
        NoMember,
        Note,
    }

    [Theory]
    [InlineData(Author.Customer, false, true)]
    [InlineData(Author.Customer, true, true)]
    [InlineData(Author.Me, false, false)]
    [InlineData(Author.Colleague, false, false)]
    [InlineData(Author.NoMember, false, false)]
    [InlineData(Author.Note, false, false)]
    public void MapMessage_SaysWhetherTheCustomerWroteIt(Author author, bool group, bool expected)
    {
        ConversationRoomItem room = new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            Title = "Khách",
            IsGroup = group,
        };

        ChatMessageItem item = OmnichannelModelMapper.MapMessage(Message(6, author), room, SessionHarness.Me, "Tôi", new Dictionary<Guid, string>(), new LocalizationService());

        Assert.Equal(expected, item.IsFromCustomer);
    }

    [SingleThreadTheory]
    [InlineData(Author.Customer, false, 0, 1)]
    [InlineData(Author.Customer, true, 0, 1)]
    [InlineData(Author.Customer, false, 2, 3)]
    [InlineData(Author.Customer, true, 2, 3)]
    [InlineData(Author.Me, false, 2, 2)]
    [InlineData(Author.Me, true, 2, 2)]
    [InlineData(Author.Colleague, false, 2, 2)]
    [InlineData(Author.Colleague, true, 2, 2)]
    [InlineData(Author.Note, false, 2, 2)]
    [InlineData(Author.Note, true, 2, 2)]
    [InlineData(Author.NoMember, false, 2, 2)]
    [InlineData(Author.NoMember, true, 2, 2)]
    public async Task BothPushes_InEitherOrder_AndAMessageTwice_LeaveTheRowAndTheSessionAtOneNumber(Author author, bool conversationFirst, int before, int after)
    {
        Workspace w = await Workspace.StartAsync(Conversation(5, 5 - before, before)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            if (conversationFirst)
            {
                w.Harness.PushConversation(Conversation(6));
                w.Harness.PushChannelMessage(Message(6, author));
            }
            else
            {
                w.Harness.PushChannelMessage(Message(6, author));
                w.Harness.PushConversation(Conversation(6));
            }

            w.Harness.PushChannelMessage(Message(6, author));
            w.Harness.PushConversation(Conversation(6));

            Assert.Equal((after, after), await w.UnreadAsync().ConfigureAwait(true));
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMarkBetweenThePushes_EndsAtZero(bool conversationFirst)
    {
        // One message waits already, so that opening the room has something to mark.
        Workspace w = await Workspace.StartAsync(Conversation(5, 4, 1)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            if (conversationFirst)
            {
                w.Harness.PushConversation(Conversation(6));
                await w.ReadAsync().ConfigureAwait(true);
                w.Harness.PushChannelMessage(Message(6, Author.Customer));
            }
            else
            {
                w.Harness.PushChannelMessage(Message(6, Author.Customer));
                await w.ReadAsync().ConfigureAwait(true);
                w.Harness.PushConversation(Conversation(6));
            }

            _ = await w.Harness.Socket.Conversations.Received(1).MarkConversationReadAsync(s_room, 6, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal((0, 0), await w.UnreadAsync().ConfigureAwait(true));
        }
    }

    [SingleThreadFact]
    public async Task AChangedMessageTheListAlreadyCounted_IsNotCountedAgain()
    {
        Workspace w = await Workspace.StartAsync(Conversation(5, 3, 2)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            w.Harness.PushChannelMessage(Message(4, Author.Customer) with { CustomerReaction = Reaction.Like });

            Assert.Equal((2, 2), await w.UnreadAsync().ConfigureAwait(true));
        }
    }

    // A change to an old message can reach a device that never held it, as a push it did not see before.
    [SingleThreadFact]
    public async Task AMessageThatLostItsFile_IsNotNews()
    {
        Workspace w = await Workspace.StartAsync(Conversation(5, 5)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            w.Harness.PushChannelMessage(WithoutItsFile(6, modSeq: 9));

            Assert.Equal((0, 0), await w.UnreadAsync().ConfigureAwait(true));
            Assert.Empty(w.Candidates);
        }
    }

    [SingleThreadFact]
    public async Task AMessageThatLostItsFile_SaysSo_AndAnOlderPushDoesNotBringTheFileBack()
    {
        Workspace w = await Workspace.OpenAsync(Conversation(5, 5)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            ChannelMessageSnapshot withFile = Message(6, Author.Customer) with
            {
                AttachmentObjectId = s_contact,
                AttachmentFileName = "anh-gia.png",
                AttachmentContentType = "image/png",
                AttachmentSizeBytes = 10,
                ModSeq = 7,
            };
            w.Harness.PushChannelMessage(withFile);
            Assert.NotNull(Assert.Single(w.Rows).Attachment);

            w.Harness.PushChannelMessage(WithoutItsFile(6, modSeq: 9));
            w.Harness.PushChannelMessage(withFile);

            MessageEntryViewModel row = Assert.Single(w.Rows);
            Assert.True(row.IsFileRemoved);
            Assert.Equal(new LocalizationService().Get("PictureRemovedByAdministrator"), row.RemovedFileText);
            Assert.Null(row.Attachment);
            Assert.Contains("noi dung", row.AccessibleSummary, StringComparison.Ordinal);
        }
    }

    // The object id is what the local store deletes its cached copy by.
    [Fact]
    public void MapMessage_OfARemovedFile_GivesNoAttachment_AndKeepsTheObjectToForget()
    {
        ConversationRoomItem room = new() { RoomId = s_room, Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer, Title = "Khách" };

        ChatMessageItem item = OmnichannelModelMapper.MapMessage(WithoutItsFile(6, modSeq: 9), room, SessionHarness.Me, "Tôi", new Dictionary<Guid, string>(), new LocalizationService());

        Assert.Equal((RemovedFileKind.Picture, s_contact), (item.RemovedFile, item.RemovedFileObjectId));
        Assert.Null(item.Attachment);
    }

    private static ChannelMessageSnapshot WithoutItsFile(long seq, long modSeq)
        => Message(seq, Author.Customer) with { AttachmentObjectId = s_contact, ModSeq = modSeq, RemovedFile = RemovedFileKind.Picture };

    [SingleThreadTheory]
    [InlineData(ChannelKind.ZaloPersonal, Author.Me, false, 0)]
    [InlineData(ChannelKind.ZaloPersonal, Author.Customer, false, 1)]
    [InlineData(ChannelKind.ZaloPersonal, Author.Customer, true, 1)]
    [InlineData(ChannelKind.FacebookPage, Author.Me, false, 0)]
    [InlineData(ChannelKind.FacebookPage, Author.Me, true, 0)]
    [InlineData(ChannelKind.FacebookPage, Author.Customer, false, 1)]
    [InlineData(ChannelKind.FacebookPage, Author.Customer, true, 1)]
    public async Task ANewConversation_ShowsUnreadOnlyWhenTheCustomerWrote(ChannelKind channel, Author author, bool conversationFirst, int expected)
    {
        Workspace w = await Workspace.StartAsync().ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            // Only a platform with a reply window says when the customer last wrote: the window's end, or 1 for never.
            long deadline = ChannelCapabilitiesTable.For(channel).ReplyWindow is not TimeSpan window ? 0
                : author == Author.Customer ? SentAtUnixMs + (long)window.TotalMilliseconds : 1;
            ConversationSnapshot conversation = Conversation(1) with { Channel = channel, ReplyDeadlineAtUnixMs = deadline };
            if (conversationFirst)
            {
                w.Harness.PushConversation(conversation);
                w.Harness.PushChannelMessage(Message(1, author));
            }
            else
            {
                // The room is not known yet: this push shows nothing, the conversation that follows does.
                w.Harness.PushChannelMessage(Message(1, author));
                w.Harness.PushConversation(conversation);
            }

            w.Harness.PushChannelMessage(Message(1, author));

            Assert.Equal((expected, expected), await w.UnreadAsync().ConfigureAwait(true));
        }
    }

    [SingleThreadTheory]
    [InlineData(1_700_000_000_000 + 86_400_000, 1)]
    [InlineData(1_700_000_000_000 + 3_600_000, 0)]
    public async Task ANewConversationWithoutAMessagePush_ShowsOneWhenItsReplyWindowOpenedWithTheLastMessage(long deadline, int expected)
    {
        Workspace w = await Workspace.StartAsync().ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            w.Harness.PushConversation(Conversation(7) with { Channel = ChannelKind.FacebookPage, ReplyDeadlineAtUnixMs = deadline });

            Assert.Equal((expected, expected), await w.UnreadAsync().ConfigureAwait(true));
        }
    }

    [SingleThreadFact]
    public async Task AReplyWithoutAMember_IsNoCandidate_AndTheCustomersNextMessageNamesThem()
    {
        Workspace w = await Workspace.StartAsync(Conversation(5, 5)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            w.Harness.PushChannelMessage(Message(6, Author.NoMember));
            Assert.Empty(w.Candidates);

            w.Harness.PushChannelMessage(Message(7, Author.Customer));
            Assert.Equal((s_room, "Khách"), Assert.Single(w.Candidates));
        }
    }

    [SingleThreadFact]
    public async Task AMessagePushedWhileTheListLoads_IsCounted()
    {
        Workspace w = await Workspace.StartAsync(Conversation(5, 5)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            // The list is computed at 5 and the load still waits for the account list.
            TaskCompletionSource<ListChannelAccountsOutcome> accounts = new();
            _ = w.Harness.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(accounts.Task);
            Task loading = w.Harness.Session.LoadRoomsAsync();

            w.Harness.PushChannelMessage(Message(6, Author.Customer));
            w.Harness.PushConversation(Conversation(6));
            accounts.SetResult(new ListChannelAccountsOutcome(OpStatus.Ok, [], false));
            await loading.ConfigureAwait(true);
            w.Harness.PushConversation(Conversation(6));

            Assert.Equal((1, 1), await w.UnreadAsync().ConfigureAwait(true));
        }
    }

    [SingleThreadTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnAccountOrContactPushBetweenThePushes_KeepsTheCount(bool contact, bool conversationFirst)
    {
        static ConversationSnapshot Pushed(long lastSeq) => Conversation(lastSeq, lastSeq == 5 ? 5 : 0) with { ChannelAccountId = s_account };

        Workspace w = await Workspace.StartAsync(Pushed(5)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            if (conversationFirst)
            {
                w.Harness.PushConversation(Pushed(6));
            }
            else
            {
                w.Harness.PushChannelMessage(Message(6, Author.Customer));
            }

            if (contact)
            {
                w.Harness.PushChannelContact(new ChannelContactSnapshot(s_contact, "Lan", string.Empty));
            }
            else
            {
                w.Harness.PushChannelAccount(new ChannelAccountSnapshot(s_account, ChannelKind.ZaloPersonal, "Zalo", ChannelAccountState.NeedsRelogin, string.Empty, 0));
            }

            w.Harness.PushChannelMessage(Message(6, Author.Customer));
            w.Harness.PushConversation(Pushed(6));
            w.Harness.PushChannelMessage(Message(6, Author.Customer));

            Assert.Equal((1, 1), await w.UnreadAsync().ConfigureAwait(true));
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMessagePushedWhileAMarkIsInFlight_StaysUnread(bool markAll)
    {
        Workspace w = await Workspace.StartAsync(Conversation(5, 4, 1)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            TaskCompletionSource<OpStatus> answer = new();
            _ = w.Harness.Socket.Conversations.MarkConversationReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(answer.Task);
            Task marking = markAll
                ? w.MarkAllReadAsync()
                : w.Harness.Session.MarkReadAsync(s_room, 5);

            w.Harness.PushChannelMessage(Message(6, Author.Customer));
            answer.SetResult(OpStatus.Ok);
            await marking.ConfigureAwait(true);
            w.Harness.PushConversation(Conversation(6));

            _ = await w.Harness.Socket.Conversations.Received(1).MarkConversationReadAsync(s_room, 5, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal((1, 1), await w.UnreadAsync().ConfigureAwait(true));
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMessageIntoTheSeenConversation_IsMarked_AndTheRowStaysReadWhileTheReplyIsOut(bool conversationFirst)
    {
        Workspace w = await Workspace.OpenAsync(Conversation(5, 5)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            TaskCompletionSource<OpStatus> answer = new();
            _ = w.Harness.Socket.Conversations.MarkConversationReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(answer.Task);

            w.Arrive(6, conversationFirst);

            _ = await w.Harness.Socket.Conversations.Received(1).MarkConversationReadAsync(s_room, 6, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(0, w.RowUnread);
            answer.SetResult(OpStatus.Ok);
            await Task.Yield();
            Assert.Equal(0, w.RowUnread);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSeenConversation_StaysReadWhileAPositionWaits_AlsoAfterAnOwnReply(bool conversationFirst)
    {
        Workspace w = await Workspace.OpenAsync(Conversation(5, 5)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            w.Arrive(6, conversationFirst);
            w.Arrive(7, conversationFirst);

            Assert.Equal(0, w.RowUnread);
            _ = await w.Harness.Socket.Conversations.DidNotReceive().MarkConversationReadAsync(s_room, 7, Arg.Any<CancellationToken>()).ConfigureAwait(true);

            w.Arrive(8, conversationFirst, Author.Me);

            Assert.Equal(0, w.RowUnread);
            w.Time.Advance(TimeSpan.FromSeconds(6));
            _ = await w.Harness.Socket.Conversations.Received(1).MarkConversationReadAsync(s_room, 7, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadTheory]
    [InlineData(OpStatus.NotFound)]
    [InlineData(OpStatus.Forbidden)]
    public async Task ACustomerPositionRefusedForGood_IsNotSentAgain_AndTheNextMessageIs(OpStatus refusal)
    {
        Workspace w = await Workspace.StartAsync(Conversation(5, 4, 1)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            _ = w.Harness.Socket.Conversations.MarkConversationReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(refusal));

            await w.OpenRoomAsync().ConfigureAwait(true);
            Assert.Equal(1, w.RowUnread);
            w.Time.Advance(TimeSpan.FromSeconds(6));
            w.LeaveRoom();
            await w.OpenRoomAsync().ConfigureAwait(true);
            w.Time.Advance(TimeSpan.FromSeconds(6));

            _ = await w.Harness.Socket.Conversations.Received(1).MarkConversationReadAsync(s_room, Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(1, w.RowUnread);

            w.Arrive(6, conversationFirst: false);
            _ = await w.Harness.Socket.Conversations.Received(1).MarkConversationReadAsync(s_room, 6, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task AConversationOpenedWithUnreadWhoseMarkFailed_StaysUnread()
    {
        Workspace w = await Workspace.StartAsync(Conversation(5, 4, 1)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            _ = w.Harness.Socket.Conversations.MarkConversationReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OpStatus.Unavailable));
            await w.OpenRoomAsync().ConfigureAwait(true);

            w.Arrive(6, conversationFirst: false);

            Assert.Equal(1, w.RowUnread);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplyBelowTheHead_LeavesTheCustomersUnseenMessage(bool conversationFirst)
    {
        Workspace w = await Workspace.OpenAsync(Conversation(5, 5)).ConfigureAwait(true);
        await using (w.ConfigureAwait(true))
        {
            w.Arrive(6, conversationFirst);
            w.Arrive(7, conversationFirst);
            w.LeaveRoom();
            w.Arrive(8, conversationFirst);
            Assert.Equal(1, w.RowUnread);

            w.Time.Advance(TimeSpan.FromSeconds(6));
            await Task.Yield();

            _ = await w.Harness.Socket.Conversations.Received(1).MarkConversationReadAsync(s_room, 7, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(1, w.RowUnread);
        }
    }

    private static ConversationSnapshot Conversation(long lastSeq, long lastReadSeq = 0, int unread = 0)
        => new(s_room, Guid.Empty, ChannelKind.ZaloPersonal, s_contact, "Khách", Guid.Empty, lastSeq, lastReadSeq, unread, SentAtUnixMs, "preview", [], []);

    private static ChannelMessageSnapshot Message(long seq, Author author)
        => new(
            Guid.Parse($"01930000-0000-7000-8000-{seq + 0xb000:x12}"),
            s_room,
            seq,
            author switch
            {
                Author.Customer => MessageDirection.Inbound,
                Author.Note => MessageDirection.InternalNote,
                Author.Me or Author.Colleague or Author.NoMember or _ => MessageDirection.Outbound,
            },
            author switch
            {
                Author.Me => SessionHarness.Me,
                Author.Colleague or Author.Note => s_colleague,
                Author.Customer or Author.NoMember or _ => Guid.Empty,
            },
            Guid.Empty,
            "noi dung",
            Guid.Empty,
            string.Empty,
            string.Empty,
            0,
            DeliveryState.Sent,
            SentAtUnixMs,
            Guid.Empty,
            false,
            Reaction.None,
            Reaction.None);

    /// <summary>A real session over a substituted socket, under a phone-sized workspace that shows the customer list.</summary>
    private sealed class Workspace : IAsyncDisposable
    {
        private readonly DiskLocalWorkspaceStore _store = MemoryStore.Open("0123456789abcdef");
        private WorkspaceViewModel _vm = null!;

        private Workspace() => this.Harness = new SessionHarness([], store: _store);

        public SessionHarness Harness { get; }

        public FakeTimeProvider Time { get; } = new();

        public IEnumerable<MessageEntryViewModel> Rows => _vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>();

        public int RowUnread => _vm.ConversationList.Conversations.Single(c => c.RoomId == s_room).UnreadCount;

        public static async Task<Workspace> OpenAsync(params ConversationSnapshot[] conversations)
        {
            Workspace w = await StartAsync(conversations).ConfigureAwait(true);
            await w.OpenRoomAsync().ConfigureAwait(true);
            return w;
        }

        public Task OpenRoomAsync() => _vm.SelectRoomAsync(s_room);

        public void LeaveRoom() => _vm.BackToConversationListCommand.Execute(null);

        /// <summary>A message and its conversation push, which the session counts until a mark is answered.</summary>
        public void Arrive(long seq, bool conversationFirst, Author author = Author.Customer)
        {
            if (conversationFirst)
            {
                this.Harness.PushConversation(Conversation(seq));
                this.Harness.PushChannelMessage(Message(seq, author));
                this.Harness.PushConversation(Conversation(seq));
            }
            else
            {
                this.Harness.PushChannelMessage(Message(seq, author));
                this.Harness.PushConversation(Conversation(seq));
            }
        }

        public List<(Guid RoomId, string SenderName)> Candidates { get; } = [];

        public static async Task<Workspace> StartAsync(params ConversationSnapshot[] conversations)
        {
            Workspace w = new();
            await w.Harness.SeedChannelRoomsAsync(conversations).ConfigureAwait(true);
            _ = w.Harness.Socket.Conversations.MarkConversationReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OpStatus.Ok));
            // A history that loads: it has nothing beyond what was pushed.
            _ = w.Harness.Socket.ChannelMessages.SyncConversationAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(call => new SyncConversationOutcome(OpStatus.Ok, false, call.Arg<long>(), []));
            _ = w.Harness.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>())
                .Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));
            _ = w.Harness.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(new GetChannelContactOutcome(OpStatus.NotFound, null));
            _ = w.Harness.Socket.Rooms.ListRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, []));
            w._vm = new WorkspaceViewModel(
                w.Harness.Session,
                new FakeSynchronousUIDispatcher(),
                new LocalizationService(),
                new FakeFilePickerService(),
                w.Time,
                onIncomingNotificationCandidate: message => w.Candidates.Add((message.RoomId, message.SenderName)));
            await w._vm.InitializeAsync().ConfigureAwait(true);
            w._vm.SetCompactLayout(true);
            w._vm.BackToConversationListCommand.Execute(null);
            await w._vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            return w;
        }

        public Task MarkAllReadAsync() => _vm.ConversationList.MarkAllConversationsReadCommand.ExecuteAsync(null);

        public async Task ReadAsync()
        {
            await _vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            _vm.BackToConversationListCommand.Execute(null);
        }

        /// <summary>The unread count of the row and of the room the session holds.</summary>
        public async Task<(int Row, int Session)> UnreadAsync()
        {
            ConversationListItemViewModel row = _vm.ConversationList.Conversations.Single(c => c.RoomId == s_room);
            IReadOnlyList<ConversationRoomItem> stored = await _store.LoadRoomsAsync().ConfigureAwait(true);
            return (row.UnreadCount, stored.Single(r => r.RoomId == s_room).UnreadCount);
        }

        public async ValueTask DisposeAsync()
        {
            await _vm.DisposeAsync().ConfigureAwait(true);
            await this.Harness.DisposeAsync().ConfigureAwait(true);
            await _store.DisposeAsync().ConfigureAwait(true);
        }
    }
}
