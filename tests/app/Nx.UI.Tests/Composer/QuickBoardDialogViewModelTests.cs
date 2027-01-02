// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace.Composer.Dialogs;
using Xunit;

namespace Nx.UI.Tests.Composer;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class QuickBoardDialogViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d1a1");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public FakeActiveRoomContext Context { get; } = new();

        public FakeTimeProvider Time { get; } = new(s_now);

        public LocalizationService Loc { get; } = new();

        public List<string> Log { get; } = [];

        public bool ComposerVisible { get; set; } = true;

        public QuickBoardDialogViewModel Vm { get; }

        public Harness(bool withRoom = true)
        {
            if (withRoom)
            {
                this.Context.ActiveRoomId = s_roomId;
                this.Context.ActiveRoom = new ConversationRoomItem
                {
                    RoomId = s_roomId,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "Team",
                };
            }

            this.Vm = new QuickBoardDialogViewModel(
                this.Session.RoomBoard,
                this.Loc,
                this.Time,
                this.Context,
                _ => this.Context.ActiveRoom,
                () => this.ComposerVisible,
                () => this.Log.Add(this.Vm!.IsOpen ? "tools-after-open" : "tools"),
                _ =>
                {
                    this.Log.Add(this.Vm!.IsOpen ? "reload-open" : "reload");
                    return Task.CompletedTask;
                },
                () => body =>
                {
                    this.Log.Add("post:" + body);
                    return Task.CompletedTask;
                });
        }

        public void ReplyUpsert(OpStatus status)
            => _ = this.Session.RoomBoard.UpsertRoomBoardItemAsync(
                    Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<RoomBoardItemKind>(), Arg.Any<string>(), Arg.Any<string>(),
                    Arg.Any<DateTimeOffset?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<(OpStatus, RoomBoardEntryItem?)>((
                    status,
                    status == OpStatus.Ok
                        ? new RoomBoardEntryItem { ItemId = Guid.NewGuid(), RoomId = s_roomId, AuthorId = Guid.NewGuid(), AuthorName = "A", Title = "t" }
                        : null)));
    }

    [Fact]
    public void OpenReminder_WhenComposerNotVisible_DoesNothing()
    {
        Harness h = new() { ComposerVisible = false };
        h.Vm.OpenReminderCommand.Execute(null);
        Assert.False(h.Vm.IsOpen);
        Assert.Empty(h.Log);
    }

    [Fact]
    public void OpenReminder_ClosesMobileToolsAndOpensEmptyReminderForm()
    {
        Harness h = new();
        h.Vm.Title = "old";
        h.Vm.Content = "old";

        h.Vm.OpenReminderCommand.Execute(null);

        Assert.Equal(["tools"], h.Log);
        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.IsReminder);
        Assert.Equal(string.Empty, h.Vm.Title);
        Assert.Equal(string.Empty, h.Vm.Content);
        Assert.Equal(h.Loc.BoardQuickReminderTitle, h.Vm.DialogTitle);
    }

    [Fact]
    public void OpenNote_OpensEmptyNoteForm()
    {
        Harness h = new();
        h.Vm.IsReminder = true;
        h.Vm.Title = "old";

        h.Vm.OpenNoteCommand.Execute(null);

        Assert.Equal(["tools"], h.Log);
        Assert.True(h.Vm.IsOpen);
        Assert.False(h.Vm.IsReminder);
        Assert.Equal(string.Empty, h.Vm.Title);
        Assert.Equal(h.Loc.BoardQuickNoteTitle, h.Vm.DialogTitle);
    }

    [Fact]
    public void DialogTitle_FollowsIsReminder_AndRaisesPropertyChanged()
    {
        Harness h = new();
        List<string?> raised = [];
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        h.Vm.IsReminder = true;

        Assert.Contains(nameof(QuickBoardDialogViewModel.DialogTitle), raised);
        Assert.Equal(h.Loc.BoardQuickReminderTitle, h.Vm.DialogTitle);
    }

    [Fact]
    public void Close_HidesTheDialog()
    {
        Harness h = new();
        h.Vm.OpenNoteCommand.Execute(null);

        h.Vm.CloseCommand.Execute(null);

        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task Confirm_WithBlankTitleAndContent_DoesNothing()
    {
        Harness h = new();
        h.Vm.OpenNoteCommand.Execute(null);
        h.Log.Clear();
        h.Vm.Title = "  ";
        h.Vm.Content = " ";

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomBoard.DidNotReceiveWithAnyArgs()
            .UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default, default).ConfigureAwait(true);
        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task Confirm_WithoutActiveRoom_DoesNothing()
    {
        Harness h = new(withRoom: false);
        h.Vm.OpenNoteCommand.Execute(null);
        h.Log.Clear();
        h.Vm.Title = "Title";

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomBoard.DidNotReceiveWithAnyArgs()
            .UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Confirm_Reminder_UpsertsTrimmedPinnedItemAtThePresetTime()
    {
        Harness h = new();
        h.Time.SetLocalTimeZone(TimeZoneInfo.Utc);
        h.ReplyUpsert(OpStatus.Ok);
        h.Vm.OpenReminderCommand.Execute(null);
        h.Log.Clear();
        h.Vm.Title = "  Call ";
        h.Vm.Content = " Lan  ";

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomBoard.Received(1).UpsertRoomBoardItemAsync(
            Guid.Empty, s_roomId, RoomBoardItemKind.Reminder, "Call", "Lan", s_now.AddHours(1), isPinned: true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Confirm_Note_UpsertsWithoutDueDate()
    {
        Harness h = new();
        h.ReplyUpsert(OpStatus.Ok);
        h.Vm.OpenNoteCommand.Execute(null);
        h.Log.Clear();
        h.Vm.Title = "Idea";

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomBoard.Received(1).UpsertRoomBoardItemAsync(
            Guid.Empty, s_roomId, RoomBoardItemKind.Note, "Idea", string.Empty, null, isPinned: true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("T", "C", "T — C")]
    [InlineData("T", "", "T")]
    public async Task Confirm_Ok_ClosesThenReloadsBoardThenPostsSummary(string title, string content, string expectedSummary)
    {
        Harness h = new();
        h.ReplyUpsert(OpStatus.Ok);
        h.Vm.OpenNoteCommand.Execute(null);
        h.Log.Clear();
        h.Vm.Title = title;
        h.Vm.Content = content;

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(["reload", "post:" + expectedSummary], h.Log);
        Assert.False(h.Vm.IsOpen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Confirm_WhenTheRoomLeftTheListOrRefusesPosting_SendsNothingAndSaysSo(bool roomGone)
    {
        Harness h = new();
        h.ReplyUpsert(OpStatus.Ok);
        h.Vm.OpenNoteCommand.Execute(null);
        h.Log.Clear();
        h.Vm.Title = "T";
        h.Context.ActiveRoom = roomGone ? null : h.Context.ActiveRoom! with { IsClosed = true };

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomBoard.DidNotReceiveWithAnyArgs()
            .UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default, default).ConfigureAwait(true);
        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.Notice.HasText);
        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task Confirm_Failure_StaysOpenWithoutReloadOrPost()
    {
        Harness h = new();
        h.ReplyUpsert(OpStatus.Forbidden);
        h.Vm.OpenNoteCommand.Execute(null);
        h.Log.Clear();
        h.Vm.Title = "T";

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(h.Vm.IsOpen);
        Assert.Equal("T", h.Vm.Title);
        Assert.Empty(h.Log);
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Bảng tin đã đủ 200 mục")]
    [InlineData(AppLocale.English, "at most 200 notes and reminders")]
    public async Task Confirm_OnAFullBoard_SaysSoWithTheLimitAndKeepsTheForm(AppLocale locale, string expected)
    {
        Harness h = new();
        h.Loc.Locale = locale;
        h.ReplyUpsert(OpStatus.Conflict);
        h.Vm.OpenNoteCommand.Execute(null);
        h.Log.Clear();
        h.Vm.Title = "T";
        h.Vm.Content = "C";

        await h.Vm.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Contains(expected, h.Vm.Notice.Text, StringComparison.Ordinal);
        Assert.True(h.Vm.IsOpen);
        Assert.Equal("T", h.Vm.Title);
        Assert.Equal("C", h.Vm.Content);
        Assert.Empty(h.Log);
    }
}
