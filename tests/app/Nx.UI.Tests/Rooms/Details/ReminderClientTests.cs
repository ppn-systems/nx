// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Messages;
using Nx.UI.Components.Views.Details.Groups;
using Nx.UI.Components.Views.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Workspace.Notifications;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Rooms.Board;
using Xunit;

namespace Nx.UI.Tests.Rooms.Details;

/// <summary>What the client does with a reminder's time: the notice, the fields, editing and the board.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ReminderClientTests
{
    private static readonly Guid s_active = NotifyLevelWorkspaceHarness.ActiveRoom;
    private static readonly Guid s_other = NotifyLevelWorkspaceHarness.OtherRoom;
    private static readonly DateTimeOffset s_now = NotifyLevelWorkspaceHarness.Now;

    // Seven hours ahead of UTC, with clocks that jump from 02:00 to 03:00 on 20 December.
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.CreateCustomTimeZone(
        "Test+7",
        TimeSpan.FromHours(7),
        "Test+7",
        "Test+7",
        "Test+8",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                new DateTime(2026, 1, 1),
                new DateTime(2026, 12, 31),
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 12, 20),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 12, 30)),
        ]);

    [Theory]
    [InlineData(false, NotifyLevel.Default, false, true)]
    [InlineData(true, NotifyLevel.Default, false, true)]
    [InlineData(false, NotifyLevel.Mentions, false, true)]
    [InlineData(false, NotifyLevel.None, false, false)]
    [InlineData(false, NotifyLevel.Default, true, false)]
    [InlineData(true, NotifyLevel.None, true, true)]
    public async Task LiveDueLine_NotifiesMembersAndItsCreator_NotTheMuted(bool mine, NotifyLevel level, bool muted, bool notified)
    {
        ConversationRoomItem room = NotifyLevelWorkspaceHarness.Room(s_other, ConversationKind.PublicChannel, level) with { IsMuted = muted };
        NotifyLevelWorkspaceHarness h = await StartAsync(room).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Push(DueLine(s_other, 2, mine));

            Assert.Equal(notified ? [s_other] : [], h.DueCandidates);
            Assert.Empty(h.Candidates);
        }
    }

    [Fact]
    public void TheMapper_MarksOnlyTheDueLine_AndPutsItIntoWords()
    {
        LocalizationService loc = new();

        ChatMessageItem due = Mapped(RoomSystemEventCodes.ReminderDue, loc);
        ChatMessageItem other = Mapped(RoomSystemEventCodes.AdministratorReopenedRoom, loc);

        Assert.Equal((true, loc.SystemEventReminderDue), (due.IsDueReminder, due.Body));
        Assert.False(other.IsDueReminder);
    }

    [Fact]
    public void TheMapper_PutsAClearForEveryoneIntoItsOwnWords()
    {
        LocalizationService loc = new();

        ChatMessageItem line = Mapped(RoomSystemEventCodes.HistoryCleared, loc);

        Assert.True(line.IsHistoryCleared);
        Assert.Equal(loc.Format("SystemEventHistoryCleared", line.SenderName), line.Body);
    }

    [Fact]
    public async Task LiveDueLine_InAWorkspaceOfTheShell_RaisesTheReminderToast()
    {
        NotifyLevelWorkspaceHarness h = new(
        [
            NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PublicChannel, NotifyLevel.Default),
            NotifyLevelWorkspaceHarness.Room(s_other, ConversationKind.PublicChannel, NotifyLevel.Default),
        ]);
        await using (h.Vm.ConfigureAwait(true))
        {
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
            await using (shell.ConfigureAwait(true))
            {
                await shell.AttachSessionAsync(h.Session).ConfigureAwait(true);
                shell.Settings.EnableNotifications = true;

                h.Push(DueLine(s_other, 2, mine: false));

                Assert.True(shell.Toast.IsVisible);
                Assert.Equal(shell.L.ToastReminderDueTitle, shell.Toast.Title);
            }
        }
    }

    private static ChatMessageItem Mapped(string code, LocalizationService loc)
        => WorkspaceModelMapper.MapMessage(
            new ChatMessageSnapshot(
                Guid.CreateVersion7(), s_active, 2, 2, Guid.CreateVersion7(), Guid.Empty, MessageKind.System, Guid.Empty, code, [], false, 1_790_000_000_000, 0, false),
            Guid.CreateVersion7(),
            "Tôi",
            loc);

    [Fact]
    public async Task OtherRoomEvents_ReadRows_AndRoomsTheListDoesNotHold_StaySilent()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(NotifyLevelWorkspaceHarness.Room(s_other, ConversationKind.PublicChannel, NotifyLevel.All))
            .ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Session.LoadMessagesAsync(s_other, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([DueLine(s_other, 2, mine: false)]));
            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            h.Push(DueLine(s_other, 3, mine: false) with { IsDueReminder = false });
            h.Push(DueLine(Guid.NewGuid(), 4, mine: false));

            Assert.Empty(h.DueCandidates);
            Assert.Empty(h.Candidates);
        }
    }

    [Fact]
    public async Task DueLineOfTheRoomOnScreen_AndOpeningThePane_ReadTheBoardAgain()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(NotifyLevelWorkspaceHarness.Room(s_other, ConversationKind.PublicChannel, NotifyLevel.All))
            .ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Session.ClearReceivedCalls();
            h.Session.RoomBoard.ClearReceivedCalls();

            h.Vm.Room.DetailsDrawer.OpenBoardCommand.Execute(null);
            _ = await h.Session.RoomBoard.Received(1).LoadRoomBoardItemsAsync(s_active, Arg.Any<CancellationToken>()).ConfigureAwait(true);

            h.Push(DueLine(s_active, 2, mine: false));
            _ = await h.Session.RoomBoard.Received(2).LoadRoomBoardItemsAsync(s_active, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    public async Task ReminderForm_PresetsTheFirstFullHourHalfAnHourAhead_AndSendsThatInstant(int minutesLater)
    {
        NotifyLevelWorkspaceHarness h = await StartBoardAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            // 12:00 UTC is 19:00 here.
            h.Time.Advance(TimeSpan.FromHours(3) + TimeSpan.FromMinutes(minutesLater));
            RoomBoardViewModel board = h.Vm.Room.Board;

            board.NewItemIsReminder = true;
            board.NewItemTitle = "Gọi lại";
            DateTime shown = board.Due.Date!.Value + board.Due.Time!.Value;
            await board.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal("2026-12-19 20:00", shown.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            _ = await h.Session.RoomBoard.Received(1).UpsertRoomBoardItemAsync(
                Guid.Empty,
                s_active,
                RoomBoardItemKind.Reminder,
                "Gọi lại",
                string.Empty,
                new DateTimeOffset(2026, 12, 19, 13, 0, 0, TimeSpan.Zero),
                isPinned: true,
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(19, 15, 0, "BoardReminderTimePast")]
    [InlineData(20, 2, 30, "BoardReminderTimeSkipped")]
    public async Task ReminderForm_RefusesATimeThatPassedOrDoesNotExist(int day, int hour, int minute, string message)
    {
        NotifyLevelWorkspaceHarness h = await StartBoardAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            RoomBoardViewModel board = h.Vm.Room.Board;
            board.NewItemIsReminder = true;
            board.NewItemTitle = "Gọi lại";
            board.Due.Date = new DateTime(2026, 12, day);
            board.Due.Time = new TimeSpan(hour, minute, 0);

            await board.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(h.Vm.L.Get(message), board.Notice.Text);
            _ = await h.Session.RoomBoard.DidNotReceiveWithAnyArgs()
                .UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default, default).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task BoardRow_ShowsItsLocalTime_AndAnEditSendsTheUntouchedTimeAsStored()
    {
        Guid itemId = Guid.NewGuid();
        DateTimeOffset due = new(2026, 12, 18, 3, 15, 42, TimeSpan.Zero);
        NotifyLevelWorkspaceHarness h = await StartBoardAsync(Stored(itemId, due)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            RoomBoardViewModel board = h.Vm.Room.Board;
            await board.ReloadAsync(s_active).ConfigureAwait(true);
            RoomBoardEntryViewModel row = Assert.Single(board.Items);
            Assert.Equal("10:15 18/12/2026", row.DueText);
            Assert.True(row.IsDuePassed);

            row.EditCommand.Execute(null);
            board.NewItemTitle = "Đổi tên";
            await board.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.RoomBoard.Received(1).UpsertRoomBoardItemAsync(
                itemId, s_active, RoomBoardItemKind.Reminder, "Đổi tên", "Nội dung", due, isPinned: true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.False(board.IsEditing);
            Assert.False(board.NewItemIsReminder);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingTheRoom_EndsTheEdit_SoTheNextSaveCreates(bool emptied)
    {
        NotifyLevelWorkspaceHarness h = await StartBoardAsync(Stored(Guid.NewGuid(), s_now.AddDays(1))).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            RoomBoardViewModel board = h.Vm.Room.Board;
            await board.ReloadAsync(s_active).ConfigureAwait(true);
            Assert.Single(board.Items).EditCommand.Execute(null);
            if (emptied)
            {
                board.NewItemTitle = string.Empty;
                board.NewItemContent = string.Empty;
            }

            await h.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
            Assert.False(board.IsEditing);
            board.NewItemTitle = "Mới";
            await board.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.RoomBoard.Received(1).UpsertRoomBoardItemAsync(
                Guid.Empty, s_other, RoomBoardItemKind.Note, "Mới", string.Empty, null, isPinned: true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task QuickDialog_PostsTheDateAndTimeWithTheReminder()
    {
        NotifyLevelWorkspaceHarness h = await StartBoardAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageComposer.QuickBoardDialog.OpenReminderCommand.Execute(null);
            h.Vm.MessageComposer.QuickBoardDialog.Title = "Gọi lại";

            await h.Vm.MessageComposer.QuickBoardDialog.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.Received(1).SendMessageAsync(
                s_active,
                Arg.Any<Guid>(),
                Arg.Is<string>(body => body.Contains("Gọi lại", StringComparison.Ordinal) && body.Contains("17:00 19/12/2026", StringComparison.Ordinal)),
                Arg.Any<QuoteReplyPreview?>(),
                false,
                Arg.Any<IReadOnlyList<Guid>>(),
                false,
                Arg.Any<IReadOnlyList<ChannelMentionWire>>(),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DateAndTimeFields_ShowOnlyForAReminder_InTheBoardAndTheQuickDialog()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                NotifyLevelWorkspaceHarness h = await StartBoardAsync().ConfigureAwait(true);
                await using (h.Vm.ConfigureAwait(true))
                {
                    BoardPaneView pane = new() { DataContext = h.Vm };
                    QuickBoardDialogView dialog = new() { DataContext = h.Vm };
                    StackPanel both = new() { Children = { pane, dialog } };
                    Window window = HeadlessWindows.Track(new Window { Width = 420, Height = 1600, Content = both });
                    window.Show();
                    try
                    {
                        h.Vm.MessageComposer.QuickBoardDialog.OpenNoteCommand.Execute(null);
                        Pump();
                        Assert.Equal((0, 0), (Fields(pane), Fields(dialog)));

                        h.Vm.Room.Board.NewItemIsReminder = true;
                        h.Vm.MessageComposer.QuickBoardDialog.OpenReminderCommand.Execute(null);
                        Pump();
                        Assert.Equal((2, 2), (Fields(pane), Fields(dialog)));
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static int Fields(Control view)
        => view.GetVisualDescendants().OfType<Control>().Count(c => c is CalendarDatePicker or TimePicker && c.IsEffectivelyVisible);

    private static void Pump()
    {
        for (int i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static ChatMessageItem DueLine(Guid roomId, long seq, bool mine)
        => NotifyLevelWorkspaceHarness.Incoming(roomId, seq, mine: mine) with { IsSystem = true, IsDueReminder = true };

    private static RoomBoardEntryItem Stored(Guid itemId, DateTimeOffset due) => new()
    {
        ItemId = itemId,
        RoomId = s_active,
        AuthorId = Guid.NewGuid(),
        AuthorName = "Lan",
        Kind = RoomBoardItemKind.Reminder,
        Title = "Họp",
        Content = "Nội dung",
        DueAtUtc = due,
        IsPinned = true,
    };

    private static async Task<NotifyLevelWorkspaceHarness> StartAsync(ConversationRoomItem other)
    {
        NotifyLevelWorkspaceHarness h = new([NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PublicChannel, NotifyLevel.Default), other]);
        _ = h.Session.RoomBoard.LoadRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>([]));
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        return h;
    }

    private static async Task<NotifyLevelWorkspaceHarness> StartBoardAsync(params RoomBoardEntryItem[] items)
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(NotifyLevelWorkspaceHarness.Room(s_other, ConversationKind.PublicChannel, NotifyLevel.All))
            .ConfigureAwait(true);
        h.Time.SetLocalTimeZone(s_zone);
        _ = h.Session.RoomBoard.LoadRoomBoardItemsAsync(s_active, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>(items));
        _ = h.Session.RoomBoard.UpsertRoomBoardItemAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<RoomBoardItemKind>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<DateTimeOffset?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, RoomBoardEntryItem?)>((OpStatus.Ok, Stored(Guid.NewGuid(), s_now.AddDays(1)))));
        return h;
    }
}
