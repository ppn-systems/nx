// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Components.Views.Timeline.Polls;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Polls;

/// <summary>The poll card of a message: what it shows, what it may do, and what the server's answers change.</summary>
[Collection("Headless")]
public sealed class PollCardTests
{
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-0000000000b2");
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

    private static PollItem Poll(long version = 2, int? mask = 1, params int[] counts) => new()
    {
        Options = ["Phở", "Cơm"],
        Counts = counts.Length == 0 ? [1, 0] : counts,
        VoterCount = counts.Length == 0 ? 1 : counts.Sum(),
        Version = version,
        ViewerMask = mask,
    };

    private static ChatMessageItem Asking(PollItem poll, bool mine = false) => new()
    {
        MessageId = s_message,
        ClientMessageId = Guid.CreateVersion7(),
        RoomId = PhoneRoom.Room,
        RoomSeq = 1,
        SenderId = mine ? PhoneRoom.Me : s_peer,
        SenderName = "A",
        IsMine = mine,
        Body = "Ăn gì?",
        CreatedAtUtc = s_now,
        DeliveryState = MessageDeliveryState.Seen,
        Poll = poll,
    };

    private static IWorkspaceSession Session()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = session.VotePollAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = session.ClosePollAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = session.RefreshPollsAsync(default, default!, default).ReturnsForAnyArgs(Task.CompletedTask);
        return session;
    }

    private static Task<WorkspaceViewModel> OpenAsync(
        IWorkspaceSession session,
        ChatMessageItem message,
        Func<ConversationRoomItem, ConversationRoomItem>? shape = null)
        => PhoneRoom.OpenAsync([message], compact: false, session, shape);

    private static MessageEntryViewModel Row(WorkspaceViewModel vm)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(r => r.MessageId == s_message);

    private static PollCardViewModel Card(WorkspaceViewModel vm) => Row(vm).Poll!;

    private static void RaisePoll(IWorkspaceSession session, PollItem poll)
        => session.PollChanged += Raise.Event<Action<Guid, Guid, PollItem>>(PhoneRoom.Room, s_message, poll);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task ATapOnAnOption_SendsTheVote_AndTheCardShowsTheQuestionAndCounts(bool mine)
    {
        IWorkspaceSession session = Session();
        await ConversationViewHost.RunAsync(() => OpenAsync(session, Asking(Poll(), mine)), host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            PollCardView card = host.View.GetVisualDescendants().OfType<PollCardView>().Single(static c => c.IsEffectivelyVisible);
            string[] texts = [.. card.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text ?? string.Empty)];
            Assert.Contains("Phở", texts);
            Assert.Contains("Cơm", texts);
            Assert.Contains(string.Format(vm.L.ActiveCulture, vm.L.Get("PollVoterCountFormat"), 1), texts);
            Assert.Contains(string.Format(vm.L.ActiveCulture, vm.L.Get("PollOptionCountFormat"), 1), texts);
            Assert.Contains(string.Format(vm.L.ActiveCulture, vm.L.Get("PollPercentFormat"), "100"), texts);

            Button second = card.GetVisualDescendants().OfType<Button>().Where(static b => b.Classes.Contains("poll-option")).ElementAt(1);
            Point at = second.TranslatePoint(new Point(second.Bounds.Width / 2, second.Bounds.Height / 2), host.Window)!.Value;
            host.Window.MouseDown(at, MouseButton.Left);
            host.Window.MouseUp(at, MouseButton.Left);
            host.Pump();

            _ = session.Received(1).VotePollAsync(PhoneRoom.Room, s_message, 2, Arg.Any<CancellationToken>());
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task ASingleChoice_ReplacesOrWithdraws_AMultipleChoiceToggles()
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await Card(vm).Options[0].VoteCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = await session.Received(1).VotePollAsync(PhoneRoom.Room, s_message, 0, Arg.Any<CancellationToken>()).ConfigureAwait(true);

            RaisePoll(session, Poll(version: 3) with { Multiple = true });
            await Card(vm).Options[1].VoteCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = await session.Received(1).VotePollAsync(PhoneRoom.Room, s_message, 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task APushedState_KeepsTheChoiceWithoutAMask_AndAnOlderOneIsIgnored()
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll(version: 5))).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            RaisePoll(session, Poll(version: 6, mask: null, counts: [3, 2]));

            Assert.True(Card(vm).Options[0].IsMine);
            Assert.Equal(60, Card(vm).Options[0].Share);
            string shown = Card(vm).VoterCountText;

            RaisePoll(session, Poll(version: 4, mask: 2, counts: [0, 1]));

            Assert.Equal(shown, Card(vm).VoterCountText);
            Assert.True(Card(vm).Options[0].IsMine);
            Assert.False(Card(vm).Options[1].IsMine);
        }
    }

    [SingleThreadFact]
    public async Task ARefusedVote_LeavesTheShownChoice_AndAsksForTheStateAgain()
    {
        IWorkspaceSession session = Session();
        _ = session.VotePollAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Conflict));
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            session.ClearReceivedCalls();

            await Card(vm).Options[1].VoteCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(Card(vm).Options[0].IsMine);
            Assert.False(Card(vm).Options[1].IsMine);
            await session.Received(1).RefreshPollsAsync(PhoneRoom.Room, Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { s_message })), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task TheShownPolls_AreAskedForWhenTheRoomIsShown_AndAfterAReconnect()
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await session.Received().RefreshPollsAsync(PhoneRoom.Room, Arg.Is<IReadOnlyList<Guid>>(ids => ids.Contains(s_message)), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            session.ClearReceivedCalls();
            ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;

            _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);

            // Offline: the last counts stay and nothing can be changed.
            Assert.Equal(2, Card(vm).Options.Count);
            Assert.False(Card(vm).Options[1].VoteCommand.CanExecute(null));
            Assert.False(Card(vm).CanClose);

            _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Connected);
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

            await session.Received().RefreshPollsAsync(PhoneRoom.Room, Arg.Is<IReadOnlyList<Guid>>(ids => ids.Contains(s_message)), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.True(Card(vm).Options[1].VoteCommand.CanExecute(null));
        }
    }

    [SingleThreadTheory]
    [InlineData("oversee")]
    [InlineData("closedRoom")]
    [InlineData("closed")]
    [InlineData("ended")]
    public async Task APollThatCannotBeChanged_OnlyShows(string why)
    {
        IWorkspaceSession session = Session();
        PollItem poll = why switch
        {
            "closed" => Poll() with { ClosedAtUtc = s_now },
            "ended" => Poll() with { ClosesAtUtc = s_now },
            _ => Poll(),
        };
        WorkspaceViewModel vm = await OpenAsync(session, Asking(poll, mine: true), room => why switch
        {
            "oversee" => room with { IsOverseeReadOnly = true },
            "closedRoom" => room with { IsClosed = true },
            _ => room,
        }).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(Card(vm).Options[0].VoteCommand.CanExecute(null));
            Assert.False(Card(vm).CanClose);
        }
    }

    [SingleThreadTheory]
    [InlineData(true, RoomMemberRole.Member, true)]
    [InlineData(false, RoomMemberRole.Member, false)]
    [InlineData(false, RoomMemberRole.Moderator, true)]
    [InlineData(false, RoomMemberRole.Owner, true)]
    public async Task Close_IsOfferedToWhoMay(bool mine, RoomMemberRole role, bool offered)
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll(), mine), room => room with { MyRole = role }).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal(offered, Card(vm).CanClose);
            if (offered)
            {
                Card(vm).CloseCommand.Execute(null);

                // It asks first: nothing is sent before the answer.
                Assert.True(vm.Room.RoomActions.Confirmation.IsOpen);
                _ = await session.DidNotReceiveWithAnyArgs().ClosePollAsync(default, default, default).ConfigureAwait(true);

                await vm.Room.RoomActions.Confirmation.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(vm.Room.RoomActions.Confirmation.IsOpen);
                _ = await session.Received(1).ClosePollAsync(PhoneRoom.Room, s_message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            }
        }
    }

    [SingleThreadFact]
    public async Task APoll_IsNeitherEditedNorForwarded()
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll(), mine: true)).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(Row(vm).CanEditMessage);
            Assert.False(Row(vm).CanShare);
            Assert.True(Row(vm).CanRecallMessage);
            Assert.True(Row(vm).HasCopyableText);

            Row(vm).ShareCommand.Execute(null);

            Assert.False(vm.MessageTimeline.ShareDialog.IsOpen);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhoVoted_IsAskedPageByPage_AndNotOfferedForAnAnonymousPoll(bool anonymous)
    {
        IWorkspaceSession session = Session();
        PollVoterItem first = new(Guid.CreateVersion7(), "Lan");
        _ = session.ListPollVotersAsync(PhoneRoom.Room, s_message, 0, Guid.Empty, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<PollVoterItem>, bool)>((OpStatus.Ok, [first], true)));
        _ = session.ListPollVotersAsync(PhoneRoom.Room, s_message, 0, first.MemberId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<PollVoterItem>, bool)>((OpStatus.Ok, [new(Guid.CreateVersion7(), "Hoa")], false)));
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll() with { Anonymous = anonymous })).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal(!anonymous, Card(vm).CanOpenVoters);
            Assert.Equal(anonymous, Card(vm).DetailText.Contains(vm.L.Get("PollAnonymousBadge"), StringComparison.Ordinal));
            if (anonymous)
            {
                return;
            }

            Card(vm).OpenVotersCommand.Execute(null);
            PollVoterSectionViewModel section = vm.MessageTimeline.PollVoters.Sections[0];
            Assert.Equal("Lan", Names(section));
            Assert.True(section.HasMore);

            section.MoreCommand.Execute(null);
            Assert.Equal("Lan, Hoa", Names(section));
            Assert.False(section.HasMore);
        }
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task WhatIsTickedInTheDialog_IsWhatIsCreated()
    {
        IWorkspaceSession session = Session();
        NewPoll? sent = null;
        _ = session.CreatePollAsync(default, default, default!, default)
            .ReturnsForAnyArgs(call =>
            {
                sent = call.ArgAt<NewPoll>(2);
                return Task.FromResult(OpStatus.Ok);
            });
        await ConversationViewHost.RunAsync(() => OpenAsync(session, Asking(Poll())), async host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            CreatePollDialogView dialog = new() { DataContext = vm };
            host.Window.Content = dialog;
            vm.MessageComposer.PollDialog.Open();
            host.Pump();
            TextBox[] boxes = [.. dialog.GetVisualDescendants().OfType<TextBox>()];
            boxes[0].Text = "Ăn gì?";
            boxes[1].Text = "Phở";
            boxes[2].Text = "Cơm";
            Named<CheckBox>(dialog, "PollMultipleCheckBox").IsChecked = true;
            Named<CheckBox>(dialog, "PollAnonymousCheckBox").IsChecked = true;
            Named<ComboBox>(dialog, "PollEndComboBox").SelectedIndex = 2;
            host.Pump();

            Button create = dialog.GetVisualDescendants().OfType<Button>().Single(static b => b.Classes.Contains("primary"));
            Assert.True(create.IsEffectivelyEnabled);
            create.Command!.Execute(null);
            host.Pump();

            await Task.Yield();
            Assert.NotNull(sent);
            Assert.Equal("Ăn gì?", sent.Question);
            Assert.Equal(["Phở", "Cơm"], sent.Options);
            Assert.True(sent.Multiple);
            Assert.True(sent.Anonymous);
            // The clock of the room is fixed; "in one day" is counted from it.
            Assert.Equal(s_now.AddDays(1), sent.ClosesAtUtc);
            Assert.False(vm.MessageComposer.PollDialog.IsOpen);
        }).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task WhenTheEndTimePasses_TheCardStopsOfferingTheVote_WithNothingElseChanging()
    {
        IWorkspaceSession session = Session();
        FakeTimeProvider time = new(s_now);
        Guid later = Guid.CreateVersion7();
        ChatMessageItem first = Asking(Poll() with { ClosesAtUtc = s_now.AddMinutes(1) }, mine: true);
        ChatMessageItem second = Asking(Poll() with { ClosesAtUtc = s_now.AddMinutes(10) }, mine: true) with { MessageId = later, RoomSeq = 2 };
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync([first, second], compact: false, session, time: time).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            PollCardViewModel Later() => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(r => r.MessageId == later).Poll!;
            Assert.True(Card(vm).Options[1].VoteCommand.CanExecute(null));
            Assert.True(Later().CanClose);

            time.Advance(TimeSpan.FromMinutes(2));
            await UntilAsync(() => !Card(vm).CanClose).ConfigureAwait(true);

            Assert.False(Card(vm).Options[1].VoteCommand.CanExecute(null));
            Assert.True(Later().Options[1].VoteCommand.CanExecute(null));

            time.Advance(TimeSpan.FromMinutes(10));
            await UntilAsync(() => !Later().CanClose).ConfigureAwait(true);

            Assert.False(Later().Options[1].VoteCommand.CanExecute(null));
        }
    }

    [SingleThreadFact]
    public async Task AnOpenedVoterList_StaysOpenWhenTheCountsChange_AndKeepsItsNamesWhenTheReadFails()
    {
        IWorkspaceSession session = Session();
        IReadOnlyList<PollVoterItem> names = [new(Guid.CreateVersion7(), "Lan")];
        OpStatus status = OpStatus.Ok;
        _ = session.ListPollVotersAsync(default, default, default, default, default)
            .ReturnsForAnyArgs(_ => Task.FromResult<(OpStatus, IReadOnlyList<PollVoterItem>, bool)>((status, names, false)));
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Card(vm).OpenVotersCommand.Execute(null);
            PollVoterSectionViewModel[] sections = [.. vm.MessageTimeline.PollVoters.Sections];
            PollCardViewModel before = Card(vm);

            names = [.. names, new(Guid.CreateVersion7(), "Hoa")];
            RaisePoll(session, Poll(version: 3, mask: null, counts: [2, 0]));

            Assert.NotSame(before, Card(vm));
            Assert.Equal("Lan, Hoa", Names(sections[0]));

            status = OpStatus.Unavailable;
            names = [];
            RaisePoll(session, Poll(version: 4, mask: null, counts: [3, 0]));

            Assert.Equal("Lan, Hoa", Names(sections[0]));
            // A list that was never opened asks for nothing.
            Assert.Empty(sections[1].Rows);
            _ = await session.DidNotReceive().ListPollVotersAsync(PhoneRoom.Room, s_message, 1, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadTheory]
    [InlineData("push", false)]
    [InlineData("push", true)]
    [InlineData("page", false)]
    [InlineData("page", true)]
    [InlineData("changes", false)]
    [InlineData("changes", true)]
    public async Task AMessageSnapshot_WithoutAMaskOrWithAnOlderPoll_KeepsWhatIsHeld(string path, bool older)
    {
        IWorkspaceSession session = Session();
        ChatMessageItem held = Asking(Poll(version: 4)) with { ModSeq = 1 };
        // A reaction, a pin or a close pushes the whole message again.
        ChatMessageItem incoming = held with
        {
            ModSeq = 9,
            IsPinned = true,
            Poll = older ? Poll(version: 2, mask: 2, counts: [0, 1]) : Poll(version: 5, mask: null, counts: [3, 2]),
        };
        ChatMessageItem newest = held with { MessageId = Guid.CreateVersion7(), ClientMessageId = Guid.CreateVersion7(), RoomSeq = 2, Poll = null };
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync([held, newest], compact: false, session).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            if (path == "push")
            {
                session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(incoming);
            }
            else
            {
                // The reload of a reconnect: the message is in the page, or below it and among the changes.
                vm.MessageTimeline.UpdateScrollAtBottom(false);
                _ = session.LoadMessagesAsync(PhoneRoom.Room, Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(path == "page" ? [incoming, newest] : [newest]));
                _ = session.SyncedChanges(PhoneRoom.Room).Returns(path == "page" ? [] : [incoming]);
                ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
                connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
                connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
            }

            await UntilAsync(() => Row(vm).IsPinned).ConfigureAwait(true);

            Assert.True(Card(vm).Options[0].IsMine);
            Assert.False(Card(vm).Options[1].IsMine);
            Assert.Equal(older ? 100 : 60, Card(vm).Options[0].Share);
        }
    }

    private static string Names(PollVoterSectionViewModel section) => string.Join(", ", section.Rows.Select(static r => r.Name));

    private static async Task UntilAsync(Func<bool> reached)
    {
        using CancellationTokenSource bound = new(TimeSpan.FromSeconds(30));
        while (!reached())
        {
            await Task.Delay(10, bound.Token).ConfigureAwait(true);
        }
    }

    private static T Named<T>(Control root, string name)
        where T : Control
        => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
}
