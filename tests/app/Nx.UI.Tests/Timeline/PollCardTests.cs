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
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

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
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll(), mine)).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            PollCardView card = host.View.GetVisualDescendants().OfType<PollCardView>().Single(static c => c.IsEffectivelyVisible);
            string[] texts = [.. card.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text ?? string.Empty)];
            Assert.Contains("Phở", texts);
            Assert.Contains("Cơm", texts);
            Assert.Contains(string.Format(vm.L.ActiveCulture, vm.L.Get("PollVoterCountFormat"), 1), texts);
            Assert.Contains(string.Format(vm.L.ActiveCulture, vm.L.Get("PollOptionResultFormat"), 1, "100"), texts);

            Button second = card.GetVisualDescendants().OfType<Button>().Where(static b => b.Classes.Contains("poll-option")).ElementAt(1);
            Point at = second.TranslatePoint(new Point(second.Bounds.Width / 2, second.Bounds.Height / 2), host.Window)!.Value;
            host.Window.MouseDown(at, MouseButton.Left);
            host.Window.MouseUp(at, MouseButton.Left);
            host.Pump();

            _ = session.Received(1).VotePollAsync(PhoneRoom.Room, s_message, 2, Arg.Any<CancellationToken>());
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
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

    [Fact]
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

    [Fact]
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

    [Fact]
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

    [Theory]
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

    [Theory]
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
                await Card(vm).CloseCommand.ExecuteAsync(null).ConfigureAwait(true);
                _ = await session.Received(1).ClosePollAsync(PhoneRoom.Room, s_message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            }
        }
    }

    [Fact]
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

            Assert.False(vm.MessageTimeline.ShareModal.IsOpen);
        }
    }

    [Theory]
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
            PollOptionViewModel option = Card(vm).Options[0];
            Assert.Equal(!anonymous, option.CanShowVoters);
            Assert.Equal(anonymous, Card(vm).DetailText.Contains(vm.L.Get("PollAnonymousBadge"), StringComparison.Ordinal));
            if (anonymous)
            {
                return;
            }

            await option.ShowVotersCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal("Lan", option.VotersText);
            Assert.True(option.HasMoreVoters);

            await option.MoreVotersCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal("Lan, Hoa", option.VotersText);
            Assert.False(option.HasMoreVoters);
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
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, async host =>
        {
            CreatePollDialogView dialog = new() { DataContext = vm };
            host.Window.Content = dialog;
            vm.MessageComposer.PollModal.Open();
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
            Assert.False(vm.MessageComposer.PollModal.IsOpen);
        }).ConfigureAwait(true);
    }

    private static T Named<T>(Control root, string name)
        where T : Control
        => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
}
