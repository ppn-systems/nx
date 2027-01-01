// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Workspace.Notifications;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;
using Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>
/// The line and card of a received friend request, the mark of the person in the inbox, and the one packet a press
/// sends.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold nothing; the view model is disposed by its test.")]
public sealed class FriendInviteCardTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000f1");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-0000000000f2");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-0000000000f3");
    private static readonly Guid s_contact = Guid.Parse("01930000-0000-7000-8000-0000000000f4");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-0000000000f5");
    private static readonly DateTimeOffset s_asked = NotifyLevelWorkspaceHarness.Now;

    private static ConversationRoomItem Customer(Guid id, string name = "Bích Ngọc", bool stranger = true) => new()
    {
        RoomId = id,
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        ExternalChannel = ChannelKind.ZaloPersonal,
        ChannelAccountId = Guid.Parse("01930000-0000-7000-8000-0000000000f6"),
        ChannelContactId = s_contact,
        Title = name,
        IsCustomerStranger = stranger,
        LastSeq = 1,
        LastReadSeq = 1,
        LastActivityAtUtc = s_asked,
    };

    private static ChannelFriendInviteItem Invite(
        ChannelFriendInviteState state = ChannelFriendInviteState.Waiting,
        ChannelFriendInviteNote note = ChannelFriendInviteNote.None)
        => new(state, note, s_asked, state is ChannelFriendInviteState.Waiting or ChannelFriendInviteState.Accepting or ChannelFriendInviteState.Declining ? null : s_asked);

    private static ChatMessageItem Asking(ChannelFriendInviteItem? invite, string body = "Cho mình kết bạn nhé", Guid? id = null, long seq = 1) => new()
    {
        MessageId = id ?? s_message,
        ClientMessageId = Guid.CreateVersion7(),
        RoomId = s_room,
        RoomSeq = seq,
        SenderId = s_contact,
        SenderName = "Bích Ngọc",
        IsFromCustomer = true,
        Body = body,
        CreatedAtUtc = s_asked.AddSeconds(seq),
        FriendInvite = invite,
    };

    private sealed class Scene(NotifyLevelWorkspaceHarness harness) : IAsyncDisposable
    {
        public NotifyLevelWorkspaceHarness Harness => harness;

        public IChannelFriendInviteWorkspaceSession Invites => (IChannelFriendInviteWorkspaceSession)harness.Session;

        public FriendInviteEntryViewModel Row => harness.Vm.MessageTimeline.TimelineEntries.OfType<FriendInviteEntryViewModel>().Single();

        public FriendInviteCard Card => this.Row.Card;

        public string Text(string key) => harness.Vm.L.Get(key);

        public string Platform => this.Text(ChannelPresentationTable.For(ChannelKind.ZaloPersonal).NameKey);

        public string Text(string key, object argument) => string.Format(harness.Vm.L.ActiveCulture, this.Text(key), argument);

        public void Push(ChannelFriendInviteItem invite)
            => this.Invites.ChannelFriendInviteChanged += Raise.Event<Action<Guid, Guid, ChannelFriendInviteItem>>(s_room, s_message, invite);

        public ValueTask DisposeAsync() => harness.Vm.DisposeAsync();
    }

    private static async Task<Scene> OpenAsync(
        IReadOnlyList<ChatMessageItem> messages,
        ConversationRoomItem? room = null,
        bool? canAnswer = true,
        OmnichannelPermissionSet? permissions = null,
        ConversationRoomItem? also = null,
        IUIDispatcher? dispatcher = null)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession, IChannelFriendInviteWorkspaceSession>();
        _ = session.OmnichannelPermissions.Returns(permissions ?? FakeWorkspaceData.AllPermissions);
        _ = ((IChannelFriendInviteWorkspaceSession)session).CanAnswerChannelFriendInvites.Returns(canAnswer);
        room ??= Customer(s_room);
        NotifyLevelWorkspaceHarness harness = new(also is null ? [room] : [room, also], dispatcher, session);
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult(messages));
        await harness.Vm.InitializeAsync().ConfigureAwait(true);
        await harness.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await harness.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        return new Scene(harness);
    }

    [Fact]
    public async Task TheLine_SaysTheGreeting_AndOnlyTheSentenceWithoutOne()
    {
        Scene scene = await OpenAsync([Asking(Invite(), "Chào shop")]).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assert.Equal(scene.Text("FriendInviteLineFormat", "Chào shop"), scene.Card.Line);
            Assert.Equal("Bích Ngọc", scene.Card.Name);
        }

        Scene empty = await OpenAsync([Asking(Invite(), "[friend.request]")]).ConfigureAwait(true);
        await using (empty.ConfigureAwait(true))
        {
            Assert.Equal(empty.Text("FriendInviteLine"), empty.Card.Line);
        }
    }

    [Fact]
    public async Task TheRowsBesideTheCard_AreNotGroupedWithIt()
    {
        ChatMessageItem before = Asking(null, "trước", Guid.CreateVersion7(), 1);
        ChatMessageItem card = Asking(Invite(), "Chào shop", s_message, 2);
        ChatMessageItem after = Asking(null, "sau", Guid.CreateVersion7(), 3);
        Scene scene = await OpenAsync([before, card, after], Customer(s_room) with { LastSeq = 3, LastReadSeq = 3 }).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            MessageEntryViewModel[] rows = [.. scene.Harness.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            Assert.Equal(2, rows.Length);
            // The one before ends its group and the one after starts one.
            Assert.True(rows[0].ShowAvatar);
            Assert.True(rows[1].ShowSenderHeader);
        }
    }

    [Theory]
    [InlineData(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, "FriendInviteWaiting", true, true, false)]
    [InlineData(ChannelFriendInviteState.Accepting, ChannelFriendInviteNote.None, "FriendInviteAccepting", true, false, false)]
    [InlineData(ChannelFriendInviteState.Declining, ChannelFriendInviteNote.None, "FriendInviteDeclining", true, false, false)]
    [InlineData(ChannelFriendInviteState.Accepted, ChannelFriendInviteNote.None, "FriendInviteAccepted", false, false, false)]
    [InlineData(ChannelFriendInviteState.Declined, ChannelFriendInviteNote.None, "FriendInviteDeclined", false, false, false)]
    [InlineData(ChannelFriendInviteState.NoLongerOpen, ChannelFriendInviteNote.None, "FriendInviteNoLongerOpen", false, false, false)]
    [InlineData(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.OutcomeUnknown, "FriendInviteOutcomeUnknownFormat", true, true, true)]
    [InlineData(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.Refused, "FriendInviteRefusedFormat", true, true, true)]
    public async Task EveryState_SaysItself_AndOffersWhatItCan(
        ChannelFriendInviteState state, ChannelFriendInviteNote note, string key, bool buttons, bool canPress, bool close)
    {
        Scene scene = await OpenAsync([Asking(Invite(state, note))]).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assert.Equal(scene.Text(key, scene.Platform), scene.Card.StateText);
            Assert.Equal(buttons, scene.Card.ShowsButtons);
            Assert.Equal(canPress, scene.Card.CanPress);
            Assert.Equal(close, scene.Card.ShowsClose);
            Assert.False(scene.Card.HasNotice);
        }
    }

    [Theory]
    [InlineData("right", "FriendInviteNoRight")]
    [InlineData("answering", "FriendInviteAnsweringOff")]
    [InlineData("account", "FriendInviteAccountNotReadyFormat")]
    public async Task WithoutTheRight_WithAnsweringOff_OrAnAccountNotActive_ThereAreNoButtons(string reason, string key)
    {
        // The conversation is assigned to a colleague and this member may not assign: the server would refuse.
        ConversationRoomItem room = reason switch
        {
            "right" => Customer(s_room) with { AssigneeMemberIds = [s_colleague] },
            "account" => Customer(s_room) with { IsExternalSendUnavailable = true },
            _ => Customer(s_room),
        };
        OmnichannelPermissionSet permissions = reason == "right"
            ? OmnichannelPermissionSet.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle)
            : FakeWorkspaceData.AllPermissions;
        Scene scene = await OpenAsync([Asking(Invite())], room, canAnswer: reason != "answering", permissions).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assert.False(scene.Card.ShowsButtons);
            Assert.False(scene.Card.ShowsClose);
            Assert.Equal(scene.Text("FriendInviteWaiting"), scene.Card.StateText);
            Assert.Equal(scene.Text(key, scene.Platform), scene.Card.NoticeText);
        }
    }

    [Fact]
    public async Task APress_SendsOnePacket_AndASecondPressSendsNone_UntilItIsAnswered()
    {
        Scene scene = await OpenAsync([Asking(Invite())]).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource<ChannelFriendInviteReply> answered = new();
            _ = scene.Invites.AnswerChannelFriendInviteAsync(default, default, default, default).ReturnsForAnyArgs(answered.Task);
            FriendInviteEntryViewModel row = scene.Row;

            row.AcceptCommand.Execute(null);
            row.AcceptCommand.Execute(null);
            row.DeclineCommand.Execute(null);

            // The row is the same object, so the focus stays; it says what is on its way.
            Assert.Same(row, scene.Row);
            Assert.Equal(scene.Text("FriendInviteAccepting"), scene.Card.StateText);
            Assert.False(scene.Card.CanPress);
            _ = await scene.Invites.Received(1).AnswerChannelFriendInviteAsync(s_room, s_message, ChannelFriendInviteAnswer.Accept, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await scene.Invites.ReceivedWithAnyArgs(1).AnswerChannelFriendInviteAsync(default, default, default, default).ConfigureAwait(true);

            answered.SetResult(new ChannelFriendInviteReply(OpStatus.Ok, ChannelFriendRequestRefusal.None, Invite(ChannelFriendInviteState.Accepted)));

            Assert.Equal(scene.Text("FriendInviteAccepted"), scene.Card.StateText);
            Assert.False(scene.Card.ShowsButtons);
        }
    }

    // The card says it can be pressed until the posted pass builds it again.
    [Fact]
    public async Task APressBeforeTheCardIsBuiltAgain_SendsNoSecondPacket()
    {
        HoldingDispatcher dispatcher = new();
        Scene scene = await OpenAsync([Asking(Invite())], dispatcher: dispatcher).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource<ChannelFriendInviteReply> answered = new();
            _ = scene.Invites.AnswerChannelFriendInviteAsync(default, default, default, default).ReturnsForAnyArgs(answered.Task);
            FriendInviteEntryViewModel row = scene.Row;
            dispatcher.IsHolding = true;

            row.AcceptCommand.Execute(null);
            Assert.True(row.Card.CanPress);
            row.AcceptCommand.Execute(null);
            row.DeclineCommand.Execute(null);

            _ = await scene.Invites.ReceivedWithAnyArgs(1).AnswerChannelFriendInviteAsync(default, default, default, default).ConfigureAwait(true);
            dispatcher.Release();
            Assert.False(row.Card.CanPress);
        }
    }

    private sealed class HoldingDispatcher : IUIDispatcher
    {
        private readonly Queue<Action> _held = new();

        public bool IsHolding { get; set; }

        public void Post(Action action)
        {
            if (this.IsHolding)
            {
                _held.Enqueue(action);
            }
            else
            {
                action();
            }
        }

        public void Release()
        {
            this.IsHolding = false;
            while (_held.TryDequeue(out Action? action))
            {
                action();
            }
        }
    }

    [Fact]
    public async Task APacketWithoutAnAnswer_SaysTheOutcomeIsNotKnown_AndNothingMoreIsSent()
    {
        Scene scene = await OpenAsync([Asking(Invite())]).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _ = scene.Invites.AnswerChannelFriendInviteAsync(default, default, default, default)
                .ReturnsForAnyArgs(Task.FromResult(new ChannelFriendInviteReply(OpStatus.Fault, ChannelFriendRequestRefusal.None, null)));

            scene.Row.DeclineCommand.Execute(null);

            Assert.Equal(scene.Text("FriendInviteOutcomeUnknownFormat", scene.Platform), scene.Card.StateText);
            Assert.False(scene.Card.HasNotice);
            Assert.False(scene.Card.ShowsClose);
            _ = await scene.Invites.ReceivedWithAnyArgs(1).AnswerChannelFriendInviteAsync(default, default, default, default).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.AnswerTooSoon, "FriendInviteAnswerTooSoon")]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.AnswerWaiting, "FriendInviteAnswerWaiting")]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.AnswerAttemptsUsed, "FriendInviteAttemptsUsed")]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.DailyCapReached, "FriendInviteDailyCap")]
    [InlineData(OpStatus.RateLimited, ChannelFriendRequestRefusal.AccountPaused, "FriendInviteAccountPausedFormat")]
    [InlineData(OpStatus.Forbidden, ChannelFriendRequestRefusal.None, "FriendInviteNoRight")]
    [InlineData(OpStatus.Conflict, ChannelFriendRequestRefusal.None, "FriendInviteChanged")]
    [InlineData(OpStatus.NotFound, ChannelFriendRequestRefusal.None, "FriendInviteGone")]
    public async Task ARefusedAnswer_IsSaidInWordsAboutAnswering(OpStatus status, ChannelFriendRequestRefusal refusal, string key)
    {
        Scene scene = await OpenAsync([Asking(Invite())]).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _ = scene.Invites.AnswerChannelFriendInviteAsync(default, default, default, default)
                .ReturnsForAnyArgs(Task.FromResult(new ChannelFriendInviteReply(status, refusal, null)));

            scene.Row.AcceptCommand.Execute(null);

            Assert.Equal(scene.Text(key, scene.Platform), scene.Card.NoticeText);
            Assert.True(scene.Card.ShowsButtons);

            // A card that changed since answers what was said.
            scene.Push(Invite(ChannelFriendInviteState.Accepting));
            Assert.False(scene.Card.HasNotice);
        }
    }

    [Fact]
    public async Task AnAnswerOfAColleague_ChangesTheOpenCard_WithoutUnreadOrNotification_AndALateOlderStateDoesNot()
    {
        Scene scene = await OpenAsync([Asking(Invite())]).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Push(Invite(ChannelFriendInviteState.Accepted));

            Assert.Equal(scene.Text("FriendInviteAccepted"), scene.Card.StateText);
            Assert.Equal(0, scene.Harness.Vm.ConversationList.Conversations.Single().UnreadCount);
            Assert.Empty(scene.Harness.Candidates);

            scene.Push(Invite(ChannelFriendInviteState.Waiting));
            scene.Push(Invite(ChannelFriendInviteState.Accepting));

            Assert.Equal(scene.Text("FriendInviteAccepted"), scene.Card.StateText);
        }
    }

    [Fact]
    public async Task TheMark_StandsInTheInboxAndTheHeader_AndGoesAsSoonAsTheServerSaysSo_AlsoForAnotherConversation()
    {
        ConversationRoomItem second = Customer(s_other, "Minh Quân");
        Scene scene = await OpenAsync([Asking(Invite())], also: second).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = scene.Harness.Vm;
            ConversationListItemViewModel open = vm.ConversationList.Conversations.Single(c => c.RoomId == s_room);
            ConversationListItemViewModel other = vm.ConversationList.Conversations.Single(c => c.RoomId == s_other);
            Assert.True(open.IsCustomerStranger);
            Assert.Equal(scene.Text("CustomerStrangerNameFormat", "Bích Ngọc"), open.AccessibleName);
            Assert.True(vm.Room.IsActiveCustomerStranger);

            scene.Harness.Session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(second with { IsCustomerStranger = false });

            other = vm.ConversationList.Conversations.Single(c => c.RoomId == s_other);
            Assert.False(other.IsCustomerStranger);
            Assert.Equal("Minh Quân", other.AccessibleName);

            scene.Harness.Session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(Customer(s_room, stranger: false));

            Assert.False(vm.ConversationList.Conversations.Single(c => c.RoomId == s_room).IsCustomerStranger);
            Assert.False(vm.Room.IsActiveCustomerStranger);
        }
    }

    [Fact]
    public async Task TheMark_NeverComesFromTheFlagOfInternalChat()
    {
        ConversationRoomItem room = Customer(s_room, stranger: false) with { IsStranger = true };
        Scene scene = await OpenAsync([Asking(Invite())], room).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assert.False(scene.Harness.Vm.ConversationList.Conversations.Single().IsCustomerStranger);
            Assert.False(scene.Harness.Vm.Room.IsActiveCustomerStranger);
        }
    }

    [Fact]
    public async Task WhileACardWaits_NoRequestIsOfferedToThisPerson()
    {
        Scene scene = await OpenAsync([Asking(Invite())]).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            ChannelFriendRequestDialogViewModel dialog = scene.Harness.Vm.CustomerInfo.ChannelFriendRequestDialog;
            Assert.False(dialog.CanOpen);

            int raised = 0;
            dialog.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(dialog.CanOpen) ? 1 : 0;
            scene.Push(Invite(ChannelFriendInviteState.Declined));

            Assert.True(dialog.CanOpen);
            Assert.True(raised > 0);
        }
    }
}
