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
using Nx.UI.ViewModels.Workspace.Rooms.Board;
using Xunit;

namespace Nx.UI.Tests.Rooms.Details;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomBoardViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d0ff");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public FakeActiveRoomContext Context { get; } = new();

        public FakeTimeProvider Time { get; } = new(s_now);

        public LocalizationService Loc { get; } = new();

        public RoomBoardViewModel Vm { get; }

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

            _ = this.Session.RoomBoard.LoadRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>([]));
            this.Vm = new RoomBoardViewModel(this.Session.RoomBoard, this.Loc, this.Time, this.Context);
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

    private static async Task AssertNoUpsertAsync(Harness h)
        => _ = await h.Session.RoomBoard.DidNotReceiveWithAnyArgs()
            .UpsertRoomBoardItemAsync(default, default, default, default!, default!, default, default, default).ConfigureAwait(true);

    [Fact]
    public async Task Create_WithBlankTitleAndContent_DoesNothing()
    {
        Harness h = new();
        h.Vm.NewItemTitle = "  ";
        await h.Vm.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);
        await AssertNoUpsertAsync(h).ConfigureAwait(true);
    }

    [Fact]
    public async Task Create_WithoutActiveRoom_DoesNothing()
    {
        Harness h = new(withRoom: false);
        h.Vm.NewItemTitle = "Title";
        await h.Vm.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);
        await AssertNoUpsertAsync(h).ConfigureAwait(true);
    }

    [Fact]
    public async Task Create_Note_SendsTrimmedTextWithoutDueDate()
    {
        Harness h = new();
        h.ReplyUpsert(OpStatus.Ok);
        h.Vm.NewItemTitle = "  Title ";
        h.Vm.NewItemContent = " Body  ";

        await h.Vm.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomBoard.Received(1).UpsertRoomBoardItemAsync(
            Guid.Empty, s_roomId, RoomBoardItemKind.Note, "Title", "Body", null, isPinned: true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Create_Reminder_DueAtThePresetTime()
    {
        Harness h = new();
        h.Time.SetLocalTimeZone(TimeZoneInfo.Utc);
        h.ReplyUpsert(OpStatus.Ok);
        h.Vm.NewItemTitle = "Call";
        h.Vm.NewItemIsReminder = true;

        await h.Vm.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomBoard.Received(1).UpsertRoomBoardItemAsync(
            Guid.Empty, s_roomId, RoomBoardItemKind.Reminder, "Call", string.Empty, s_now.AddHours(1), isPinned: true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Create_Ok_ClearsTitleAndContentKeepsReminderFlagAndReloads()
    {
        Harness h = new();
        h.ReplyUpsert(OpStatus.Ok);
        h.Vm.NewItemTitle = "Call";
        h.Vm.NewItemContent = "x";
        h.Vm.NewItemIsReminder = true;

        await h.Vm.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(string.Empty, h.Vm.NewItemTitle);
        Assert.Equal(string.Empty, h.Vm.NewItemContent);
        Assert.True(h.Vm.NewItemIsReminder);
        _ = await h.Session.RoomBoard.Received(1).LoadRoomBoardItemsAsync(s_roomId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Create_Failure_KeepsInputs()
    {
        Harness h = new();
        h.ReplyUpsert(OpStatus.Forbidden);
        h.Vm.NewItemTitle = "Call";
        h.Vm.NewItemContent = "x";

        await h.Vm.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal("Call", h.Vm.NewItemTitle);
        Assert.Equal("x", h.Vm.NewItemContent);
        _ = await h.Session.RoomBoard.DidNotReceiveWithAnyArgs().LoadRoomBoardItemsAsync(default, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Bảng tin đã đủ 200 mục")]
    [InlineData(AppLocale.English, "at most 200 notes and reminders")]
    public async Task Create_OnAFullBoard_SaysSoWithTheLimitAndKeepsInputs(AppLocale locale, string expected)
    {
        Harness h = new();
        h.Loc.Locale = locale;
        h.ReplyUpsert(OpStatus.Conflict);
        h.Vm.NewItemTitle = "Call";
        h.Vm.NewItemContent = "x";

        await h.Vm.CreateCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Contains(expected, h.Vm.Notice.Text, StringComparison.Ordinal);
        Assert.Equal("Call", h.Vm.NewItemTitle);
        Assert.Equal("x", h.Vm.NewItemContent);
    }

    [Fact]
    public async Task Reload_BuildsEntriesWithRelativeTimestamps()
    {
        Harness h = new();
        Guid itemId = Guid.NewGuid();
        _ = h.Session.RoomBoard.LoadRoomBoardItemsAsync(s_roomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>(
            [
                new RoomBoardEntryItem
                {
                    ItemId = itemId, RoomId = s_roomId, AuthorId = Guid.NewGuid(), AuthorName = "Lan", Title = "T", Content = "C",
                    UpdatedAtUtc = s_now.AddMinutes(-5),
                },
            ]));

        await h.Vm.ReloadAsync(s_roomId).ConfigureAwait(true);

        RoomBoardEntryViewModel entry = Assert.Single(h.Vm.Items);
        Assert.Equal(itemId, entry.ItemId);
        Assert.Equal("Lan", entry.AuthorDisplayName);
        Assert.False(string.IsNullOrEmpty(entry.TimestampText));
    }

    [Fact]
    public async Task EntryDelete_Ok_DeletesFromActiveRoomAndReloads()
    {
        Harness h = new();
        Guid itemId = Guid.NewGuid();
        _ = h.Session.RoomBoard.LoadRoomBoardItemsAsync(s_roomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>(
                [new RoomBoardEntryItem { ItemId = itemId, RoomId = s_roomId, AuthorId = Guid.NewGuid(), AuthorName = "A", Title = "T" }]));
        _ = h.Session.RoomBoard.DeleteRoomBoardItemAsync(s_roomId, itemId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        await h.Vm.ReloadAsync(s_roomId).ConfigureAwait(true);

        await h.Vm.Items[0].DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomBoard.Received(1).DeleteRoomBoardItemAsync(s_roomId, itemId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await h.Session.RoomBoard.Received(2).LoadRoomBoardItemsAsync(s_roomId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task EntryDelete_WithoutActiveRoom_DoesNothing()
    {
        Harness h = new(withRoom: false);
        Guid itemId = Guid.NewGuid();
        _ = h.Session.RoomBoard.LoadRoomBoardItemsAsync(s_roomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>(
                [new RoomBoardEntryItem { ItemId = itemId, RoomId = s_roomId, AuthorId = Guid.NewGuid(), AuthorName = "A", Title = "T" }]));
        await h.Vm.ReloadAsync(s_roomId).ConfigureAwait(true);

        await h.Vm.Items[0].DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.RoomBoard.DidNotReceiveWithAnyArgs().DeleteRoomBoardItemAsync(default, default, default).ConfigureAwait(true);
    }
}
