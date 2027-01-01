// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Components.Views.Timeline.Polls;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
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

/// <summary>
/// What the poll card shows while a vote is on its way and when it ended, the list of who voted, the question before
/// ending, and the sizes of what a finger touches.
/// </summary>
[Collection("Headless")]
public sealed class PollCardLookHeadlessTests
{
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-0000000000b1");
    private static readonly Guid s_otherRoom = Guid.Parse("01930000-0000-7000-8000-0000000000b2");
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

    private static PollItem Poll(long version = 2, int? mask = 0, bool multiple = false, params int[] counts) => new()
    {
        Options = ["Phở", "Cơm", "Bún"],
        Counts = counts.Length == 0 ? [1, 0, 0] : counts,
        VoterCount = counts.Length == 0 ? 1 : counts.Max(),
        Version = version,
        ViewerMask = mask,
        Multiple = multiple,
    };

    private static ChatMessageItem Asking(PollItem poll) => new()
    {
        MessageId = s_message,
        ClientMessageId = Guid.CreateVersion7(),
        RoomId = PhoneRoom.Room,
        RoomSeq = 1,
        SenderId = PhoneRoom.Me,
        SenderName = "A",
        IsMine = true,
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
        _ = session.ListPollVotersAsync(default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult<(OpStatus, IReadOnlyList<PollVoterItem>, bool)>(
                (OpStatus.Ok, [new(Guid.CreateVersion7(), "Lan Anh"), new(Guid.CreateVersion7(), "Hoàng Minh")], true)));
        return session;
    }

    private static Task<WorkspaceViewModel> OpenAsync(IWorkspaceSession session, PollItem poll, bool compact = false)
        => PhoneRoom.OpenAsync([Asking(poll)], compact, session);

    private static PollCardViewModel Card(WorkspaceViewModel vm)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(r => r.MessageId == s_message).Poll!;

    private static void Push(IWorkspaceSession session, PollItem poll)
        => session.PollChanged += Raise.Event<Action<Guid, Guid, PollItem>>(PhoneRoom.Room, s_message, poll);

    private static PollCardView CardView(ConversationViewHost host)
        => host.View.GetVisualDescendants().OfType<PollCardView>().Single(static c => c.IsEffectivelyVisible);

    private static Button[] OptionButtons(Control root)
        => [.. root.GetVisualDescendants().OfType<Button>().Where(static b => b.Classes.Contains("poll-option"))];

    [SingleThreadFact]
    public async Task TwoQuickTicks_EndWithBoth_SentOneAfterTheOther_AndAPushDoesNotUndoThem()
    {
        IWorkspaceSession session = Session();
        List<(int Mask, TaskCompletionSource<OpStatus> Answer)> sent = [];
        _ = session.VotePollAsync(default, default, default, default).ReturnsForAnyArgs(call =>
        {
            TaskCompletionSource<OpStatus> answer = new();
            sent.Add((call.ArgAt<int>(2), answer));
            return answer.Task;
        });
        WorkspaceViewModel vm = await OpenAsync(session, Poll(multiple: true)).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Task first = Card(vm).Options[0].VoteCommand.ExecuteAsync(null);
            Task second = Card(vm).Options[1].VoteCommand.ExecuteAsync(null);

            Assert.Equal([1], sent.Select(static s => s.Mask));
            Assert.True(Card(vm).Options[0].VoteCommand.CanExecute(null));
            Assert.True(Card(vm).Options[1].IsSending);

            // Somebody else voted: the counts move, the wish stays.
            Push(session, Poll(version: 3, mask: null, multiple: true, counts: [2, 0, 0]));
            Assert.True(Card(vm).Options[0].IsChosen);
            Assert.True(Card(vm).Options[1].IsChosen);

            sent[0].Answer.SetResult(OpStatus.Ok);
            await UntilAsync(() => sent.Count == 2).ConfigureAwait(true);
            Assert.Equal(3, sent[1].Mask);
            sent[1].Answer.SetResult(OpStatus.Ok);
            await Task.WhenAll(first, second).ConfigureAwait(true);

            Push(session, Poll(version: 5, mask: 3, multiple: true, counts: [2, 1, 0]));
            Assert.Equal(2, sent.Count);
            Assert.True(Card(vm).Options[1].HasCheck);
            Assert.False(Card(vm).Options[1].IsSending);
        }
    }

    [SingleThreadFact]
    public async Task AReplyThatALaterPushPassed_StillSetsTheMark()
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Poll(mask: 1)).ConfigureAwait(true);
        _ = session.VotePollAsync(default, default, default, default).ReturnsForAnyArgs(_ =>
        {
            // Somebody voted after the member, and that push is here before the reply to the member's vote.
            Push(session, Poll(version: 4, mask: null, counts: [1, 2, 0]));
            Assert.True(Card(vm).Options[1].IsSending);
            Push(session, Poll(version: 3, mask: 2, counts: [1, 1, 0]));
            return Task.FromResult(OpStatus.Ok);
        });
        await using (vm.ConfigureAwait(true))
        {
            await Card(vm).Options[1].VoteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(Card(vm).Options[1].HasCheck);

            Push(session, Poll(version: 5, mask: null, counts: [1, 3, 0]));

            Assert.True(Card(vm).Options[1].HasCheck);
            Assert.False(Card(vm).Options[0].IsChosen);
            Assert.Equal("100%", Card(vm).Options[1].PercentText);
        }
    }

    [SingleThreadFact]
    public async Task ARefusedVote_PutsTheMarkBack_AndNoCountMovedMeanwhile()
    {
        IWorkspaceSession session = Session();
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.VotePollAsync(default, default, default, default).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenAsync(session, Poll(mask: 1)).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Task vote = Card(vm).Options[1].VoteCommand.ExecuteAsync(null);

            Assert.True(Card(vm).Options[1].IsSending);
            Assert.False(Card(vm).Options[0].IsChosen);
            Assert.Contains(vm.L.Get("PollSendingSuffix"), Card(vm).Options[1].AccessibleName, StringComparison.Ordinal);
            Assert.Equal(0, Card(vm).Options[1].Share);

            answer.SetResult(OpStatus.Conflict);
            await vote.ConfigureAwait(true);

            Assert.True(Card(vm).Options[0].HasCheck);
            Assert.False(Card(vm).Options[1].IsChosen);
        }
    }

    [SingleThreadTheory]
    [InlineData(4, 4, 1, true)]
    [InlineData(4, 1, 1, false)]
    public async Task AnEndedPoll_MarksTheMostVoted_AndATieMarksEach(int first, int second, int third, bool tie)
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Poll(counts: [first, second, third]) with { ClosedAtUtc = s_now }).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal([true, tie, false], Card(vm).Options.Select(static o => o.IsTop));
            string suffix = vm.L.Get(tie ? "PollTiedSuffix" : "PollTopSuffix");
            Assert.EndsWith(suffix, Card(vm).Options[0].AccessibleName, StringComparison.Ordinal);
            Assert.DoesNotContain(suffix, Card(vm).Options[2].AccessibleName, StringComparison.Ordinal);
            Assert.All(Card(vm).Options, static o => Assert.False(o.ShowEmptyMark));
            Assert.All(Card(vm).Options, static o => Assert.False(o.HasMarkColumn));
            Assert.Equal(vm.L.Get("PollClosedBadge"), Card(vm).DetailText);
        }
    }

    [SingleThreadTheory]
    [InlineData(true, "PollNobodyVoted")]
    [InlineData(false, "PollNobodyVotedYet")]
    public async Task APollNobodyVotedIn_ShowsNoShareAndNoWinner(bool ended, string footer)
    {
        IWorkspaceSession session = Session();
        PollItem poll = Poll(counts: [0, 0, 0]) with { ClosedAtUtc = ended ? s_now : null };
        WorkspaceViewModel vm = await OpenAsync(session, poll).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal(vm.L.Get(footer), Card(vm).VoterCountText);
            Assert.All(Card(vm).Options, static o => Assert.False(o.HasPercent || o.IsTop));
            Assert.False(Card(vm).CanOpenVoters);
        }
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task AfterAVoteByKeyboard_TheFocusIsOnTheSameOption()
    {
        IWorkspaceSession session = Session();
        _ = session.VotePollAsync(default, default, default, default).ReturnsForAnyArgs(_ =>
        {
            Push(session, Poll(version: 3, mask: 2, counts: [1, 1, 0]));
            return Task.FromResult(OpStatus.Ok);
        });
        await ConversationViewHost.RunAsync(() => OpenAsync(session, Poll()), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Button before = OptionButtons(CardView(host))[1];
            _ = before.Focus(NavigationMethod.Tab);
            host.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            host.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            host.Pump();

            Button after = OptionButtons(CardView(host))[1];
            Assert.NotSame(before, after);
            Assert.Same(after, host.Window.FocusManager!.GetFocusedElement());
            Assert.Contains(host.Workspace.L.Get("PollOptionSelectedFormat").Replace("{0}", "Cơm", StringComparison.Ordinal), AutomationProperties.GetName(after), StringComparison.Ordinal);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [SingleThreadTheory]
    [InlineData("anonymous")]
    [InlineData("offline")]
    public async Task TheVoters_AreNotOffered(string why)
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Poll() with { Anonymous = why == "anonymous" }).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            if (why == "offline")
            {
                _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);
                ((ISessionConnectionWorkspaceSession)session).ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
            }

            Assert.False(Card(vm).CanOpenVoters);
        }
    }

    [SingleThreadFact]
    public async Task TheVotersList_ReadsOnlyTheOpenedOption_AndClosesWithTheRoom()
    {
        IWorkspaceSession session = Session();
        ConversationRoomItem other = new()
        {
            RoomId = s_otherRoom,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "Phòng khác",
        };
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync([Asking(Poll(counts: [1, 3, 2]))], compact: false, session, also: other).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Card(vm).OpenVotersCommand.Execute(null);
            PollVotersViewModel list = vm.MessageTimeline.PollVoters;

            Assert.True(list.IsOpen);
            Assert.Equal([false, true, false], list.Sections.Select(static s => s.IsExpanded));
            _ = await session.Received(1).ListPollVotersAsync(PhoneRoom.Room, s_message, 1, Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(["Lan Anh", "Hoàng Minh"], list.Sections[1].Rows.Select(static r => r.Name));
            Assert.True(list.Sections[1].HasMore);

            list.Sections[0].ToggleCommand.Execute(null);
            _ = await session.Received(1).ListPollVotersAsync(PhoneRoom.Room, s_message, 0, Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);

            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);

            Assert.False(list.IsOpen);
            Assert.Empty(list.Sections);
        }
    }

    [SingleThreadFact]
    public async Task AFailedRead_OffersToTryAgain()
    {
        IWorkspaceSession session = Session();
        _ = session.ListPollVotersAsync(default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult<(OpStatus, IReadOnlyList<PollVoterItem>, bool)>((OpStatus.Unavailable, [], false)));
        WorkspaceViewModel vm = await OpenAsync(session, Poll()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Card(vm).OpenVotersCommand.Execute(null);
            PollVoterSectionViewModel section = vm.MessageTimeline.PollVoters.Sections[0];
            Assert.True(section.HasFailed);
            Assert.False(section.IsEmpty);

            _ = session.ListPollVotersAsync(default, default, default, default, default)
                .ReturnsForAnyArgs(Task.FromResult<(OpStatus, IReadOnlyList<PollVoterItem>, bool)>((OpStatus.Ok, [new(Guid.CreateVersion7(), "Lan Anh")], false)));
            section.RetryCommand.Execute(null);

            Assert.False(section.HasFailed);
            Assert.Equal("Lan Anh", Assert.Single(section.Rows).Name);
        }
    }

    [SingleThreadTheory]
    [InlineData("recalled")]
    [InlineData("expired")]
    [InlineData("closed")]
    public async Task TheQuestionAndTheList_CloseWhenThePollGoes(string how)
    {
        IWorkspaceSession session = Session();
        FakeTimeProvider time = new(s_now);
        ChatMessageItem message = Asking(Poll()) with { ExpiresAtUtc = how == "expired" ? s_now.AddMinutes(1) : null };
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync([message], compact: false, session, time: time).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Card(vm).CloseCommand.Execute(null);
            Assert.True(vm.Room.RoomActions.Confirmation.IsOpen);
            Card(vm).OpenVotersCommand.Execute(null);

            if (how == "recalled")
            {
                session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Asking(Poll()) with { IsRecalled = true, ModSeq = 9, Body = string.Empty });
                await UntilAsync(() => !vm.MessageTimeline.PollVoters.IsOpen).ConfigureAwait(true);
            }
            else if (how == "expired")
            {
                time.Advance(TimeSpan.FromMinutes(2));
                await UntilAsync(() => !vm.MessageTimeline.PollVoters.IsOpen).ConfigureAwait(true);
            }
            else
            {
                // A poll that takes no more votes: the question goes, who voted can still be read.
                Push(session, Poll(version: 3, mask: null) with { ClosedAtUtc = s_now });
            }

            Assert.False(vm.Room.RoomActions.Confirmation.IsOpen);
            Assert.Equal(how == "closed", vm.MessageTimeline.PollVoters.IsOpen);
            _ = await session.DidNotReceiveWithAnyArgs().ClosePollAsync(default, default, default).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(320, AppLocale.Vietnamese)]
    [InlineData(360, AppLocale.Vietnamese)]
    [InlineData(360, AppLocale.English)]
    [InlineData(390, AppLocale.English)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task OnAPhone_EveryControlIsBigEnough_AndNothingIsCut(int width, AppLocale locale)
    {
        IWorkspaceSession session = Session();
        await ConversationViewHost.RunAsync(() => OpenAsync(session, Poll(counts: [3, 1, 0]), compact: true), host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            vm.L.Locale = locale;
            PhoneRoom.AddTheme(host.Window);
            host.Window.Height = 740;
            host.Pump();
            AssertFits(CardView(host), "card");

            Card(vm).OpenVotersCommand.Execute(null);
            PollVotersDialogView voters = new() { DataContext = vm };
            host.Window.Content = voters;
            host.Pump();
            AssertFits(voters, "voters");

            vm.MessageTimeline.PollVoters.CloseCommand.Execute(null);
            CreatePollDialogView create = new() { DataContext = vm };
            host.Window.Content = create;
            vm.MessageComposer.PollDialog.Open();
            vm.MessageComposer.PollDialog.AddOptionCommand.Execute(null);
            vm.MessageComposer.PollDialog.Options[0].Text = "a";
            vm.MessageComposer.PollDialog.Options[1].Text = "a";
            host.Pump();
            AssertFits(create, "create");

            // The button stays on screen with a keyboard over half of it.
            host.Window.Height = 360;
            host.Pump();
            Button submit = create.GetVisualDescendants().OfType<Button>().Single(static b => b.Classes.Contains("primary"));
            Assert.True(submit.TranslatePoint(new Point(0, submit.Bounds.Height), host.Window)!.Value.Y <= 360);
            vm.MessageComposer.PollDialog.IsOpen = false;
            return Task.CompletedTask;
        }, width).ConfigureAwait(true);
    }

    private static void AssertFits(Control root, string what)
    {
        List<string> wrong = [];
        foreach (Control control in root.GetVisualDescendants().OfType<Control>()
                     .Where(static c => c is Button or CheckBox or ComboBox or TextBox && c.IsEffectivelyVisible && c.TemplatedParent is not (TextBox or ComboBox or ScrollViewer or Avalonia.Controls.Primitives.ScrollBar)))
        {
            if (control.Bounds.Width < 44 || control.Bounds.Height < 44)
            {
                wrong.Add($"{what}: {control.GetType().Name} {control.Name} is {control.Bounds.Width:0}x{control.Bounds.Height:0}");
            }
        }

        foreach (TextBlock text in root.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
        {
            if (text.FontSize < 12)
            {
                wrong.Add($"{what}: {text.FontSize} for {text.Text}");
            }

            Point end = text.TranslatePoint(new Point(text.Bounds.Width, 0), root)!.Value;
            if (end.X > root.Bounds.Width + 0.5
                || text.TextLayout.Height > text.Bounds.Height + 0.5
                || (text.TextTrimming == Avalonia.Media.TextTrimming.None && text.TextLayout.Width > text.Bounds.Width + 0.5))
            {
                wrong.Add($"{what}: cut {text.Text}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task EnterInAnOption_GoesOn_AndAddsOneAfterTheLast()
    {
        IWorkspaceSession session = Session();
        await ConversationViewHost.RunAsync(() => OpenAsync(session, Poll()), host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            CreatePollDialogView dialog = new() { DataContext = vm };
            host.Window.Content = dialog;
            vm.MessageComposer.PollDialog.Open();
            host.Pump();
            // The question, then the options; the ending's combo box holds a box of its own.
            TextBox[] Boxes() => [.. dialog.GetVisualDescendants().OfType<TextBox>().Where(static b => b.TemplatedParent is not ComboBox)];
            void Enter()
            {
                host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                host.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                host.Pump();
            }

            _ = Boxes()[1].Focus();
            Boxes()[1].Text = "Phở";
            Enter();
            Assert.Same(Boxes()[2], host.Window.FocusManager!.GetFocusedElement());

            // The last one is empty: nothing happens.
            Enter();
            Assert.Equal(3, Boxes().Length);

            Boxes()[2].Text = "Cơm";
            Enter();
            Assert.Equal(4, Boxes().Length);
            Assert.Same(Boxes()[3], host.Window.FocusManager.GetFocusedElement());
            Assert.True(vm.MessageComposer.PollDialog.IsOpen);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    private static async Task UntilAsync(Func<bool> reached)
    {
        using CancellationTokenSource bound = new(TimeSpan.FromSeconds(30));
        while (!reached())
        {
            await Task.Delay(10, bound.Token).ConfigureAwait(true);
        }
    }
}
