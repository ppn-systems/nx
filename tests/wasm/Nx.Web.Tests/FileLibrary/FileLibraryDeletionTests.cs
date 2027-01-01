// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.FileLibrary;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.FileLibrary;

/// <summary>Choosing files of the library and the run that deletes them, without any page.</summary>
public sealed class FileLibraryDeletionTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly IFileLibrarySocketClient _client = Substitute.For<IFileLibrarySocketClient>();
    private readonly List<(Guid[] Ids, bool WithCopies)> _sent = [];
    private readonly HashSet<string> _rights = [AdminPermissions.FileLibraryRead, AdminPermissions.FileLibraryDelete];
    private Func<Guid[], Task<LibraryDeletionSnapshot>> _answer = static ids => Task.FromResult(All(ids, OpStatus.Ok));
    private bool _offline;

    public FileLibraryDeletionTests()
    {
        _ = _client.GetFiguresAsync(default).ReturnsForAnyArgs(Task.FromResult(LibraryData.Figures()));
        _ = _client.GetLinksAsync(default!, default, default).ReturnsForAnyArgs(
            call => Task.FromResult(LibraryData.Links(call.ArgAt<IReadOnlyList<Guid>>(0), call.ArgAt<LibraryLinkIntent>(1))));
        _ = _client.DeleteAsync(default!, default, default).ReturnsForAnyArgs(call =>
        {
            Guid[] ids = [.. call.ArgAt<IReadOnlyList<Guid>>(0)];
            _sent.Add((ids, call.ArgAt<bool>(1)));
            return _answer(ids);
        });
    }

    [Fact]
    public async Task OnlyFilesOfMessages_InRoomsAndCustomerConversations_CanBeChosen()
    {
        LibraryFileSnapshot[] files =
        [
            LibraryData.File(),
            LibraryData.File(isPrivate: true, mayOpen: false),
            LibraryData.File(LibraryPlace.Direct, mayOpen: false),
            LibraryData.File(LibraryPlace.Customer),
            // A contact's picture and a quick reply's file: files of customers that no message holds.
            LibraryData.File(LibraryPlace.Customer, inMessage: false),
            LibraryData.File(LibraryPlace.Profile),
            LibraryData.File(LibraryPlace.StaffRecord),
            LibraryData.File(LibraryPlace.DataExport),
            LibraryData.File(LibraryPlace.Unused),
        ];
        FileLibraryScreen screen = await this.ShownAsync(files).ConfigureAwait(true);

        screen.ChooseAll();
        screen.Press(files[4], shift: false);

        Assert.Equal(4, screen.Choice.Count);
        Assert.All(files.Take(4), f => Assert.True(screen.Choice.Has(f.ObjectId)));
    }

    [Fact]
    public async Task ShiftAndAPress_ChooseTheRowOfCards_InEitherDirection_AndAPlainPressUnticks()
    {
        LibraryFileSnapshot[] files = [LibraryData.File(size: 1), LibraryData.File(LibraryPlace.Customer, size: 2, inMessage: false), LibraryData.File(size: 4), LibraryData.File(size: 8), LibraryData.File(size: 16)];
        FileLibraryScreen screen = await this.ShownAsync(files).ConfigureAwait(true);

        screen.Press(files[3], shift: false);
        screen.Press(files[0], shift: true);

        Assert.Equal((3, 13L), (screen.Choice.Count, screen.Choice.Bytes));
        Assert.False(screen.Choice.Has(files[4].ObjectId));

        screen.Press(files[2], shift: false);

        Assert.Equal((2, 9L), (screen.Choice.Count, screen.Choice.Bytes));
    }

    [Fact]
    public async Task AtMost200Files_AreChosenAtOnce()
    {
        LibraryFileSnapshot[] files = Files(205);
        FileLibraryScreen screen = await this.ShownAsync(files).ConfigureAwait(true);

        screen.ChooseAll();
        screen.Press(files[204], shift: false);
        screen.Press(files[204], shift: true);

        Assert.Equal((200, true), (screen.Choice.Count, screen.Choice.IsFull));
        Assert.False(screen.Choice.Has(files[204].ObjectId));
    }

    [Fact]
    public async Task WithoutTheSecondRight_NothingIsChosen_Asked_OrSent()
    {
        _ = _rights.Remove(AdminPermissions.FileLibraryDelete);
        LibraryFileSnapshot file = LibraryData.File();
        FileLibraryScreen screen = await this.ShownAsync([file]).ConfigureAwait(true);
        await screen.OpenAsync(file).ConfigureAwait(true);

        screen.Press(file, shift: false);
        screen.ChooseAll();
        screen.AskDelete();
        screen.AskDeleteOpen();
        await screen.ConfirmDeleteAsync().ConfigureAwait(true);

        Assert.Equal(0, screen.Choice.Count);
        Assert.Null(screen.Deletion);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task AskingSendsNothing_AndTheCopiesStayUnlessTicked()
    {
        FileLibraryScreen screen = await this.ShownAsync(Files(2)).ConfigureAwait(true);
        screen.ChooseAll();
        screen.AskDelete();

        Assert.Empty(_sent);
        Assert.False(screen.WithCopies);
        await screen.ConfirmDeleteAsync().ConfigureAwait(true);
        Assert.False(Assert.Single(_sent).WithCopies);

        screen.CloseDeletion();
        FileLibraryScreen other = await this.ShownAsync(Files(1)).ConfigureAwait(true);
        other.ChooseAll();
        other.AskDelete();
        other.WithCopies = true;
        await other.ConfirmDeleteAsync().ConfigureAwait(true);
        Assert.True(_sent[^1].WithCopies);

        other.CloseDeletion();
        LibraryFileSnapshot again = LibraryData.File();
        _ = _client.ListAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(LibraryData.Page(false, again)));
        await other.ShowAsync(new LibraryFilter()).ConfigureAwait(true);
        other.ChooseAll();
        other.AskDelete();
        Assert.False(other.WithCopies);
    }

    [Theory]
    [InlineData(19, false)]
    [InlineData(20, true)]
    public async Task FromTwentyFilesOn_TheNumberIsTyped(int count, bool typed)
    {
        FileLibraryScreen screen = await this.ShownAsync(Files(count)).ConfigureAwait(true);
        screen.ChooseAll();
        screen.AskDelete();

        Assert.Equal(typed, screen.MustTypeNumber);
        Assert.Equal(!typed, screen.CanConfirm);
        screen.TypedNumber = "2";
        Assert.Equal(!typed, screen.CanConfirm);
        screen.TypedNumber = " 20 ";
        Assert.True(screen.CanConfirm);
    }

    [Fact]
    public async Task PacketsOfTwenty_GoOneAfterTheOther_NoFasterThanOneASecond()
    {
        LibraryFileSnapshot[] files = Files(45);
        FileLibraryScreen screen = await this.ShownAsync(files).ConfigureAwait(true);
        Task run = this.StartAsync(screen);

        Assert.Equal(20, Assert.Single(_sent).Ids.Length);
        _time.Advance(TimeSpan.FromMilliseconds(999));
        await Task.Yield();
        _ = Assert.Single(_sent);
        await this.FinishAsync(run).ConfigureAwait(true);

        Assert.Equal([20, 20, 5], _sent.Select(static s => s.Ids.Length));
        Assert.Equal(files.Select(static f => f.ObjectId), _sent.SelectMany(static s => s.Ids));
        Assert.Equal((45, LibraryRunEnd.Finished, 0), (screen.Run.Deleted, screen.Run.End!.Value, screen.Files.Count));
    }

    [Theory]
    [InlineData(OpStatus.Ok, 1, 0, 0, 0, 0, false, false)]
    [InlineData(OpStatus.NotFound, 0, 1, 0, 0, 0, false, false)]
    [InlineData(OpStatus.Forbidden, 0, 0, 1, 0, 0, true, false)]
    [InlineData(OpStatus.Conflict, 0, 0, 0, 1, 0, true, true)]
    [InlineData(OpStatus.Unavailable, 0, 0, 0, 0, 1, true, true)]
    [InlineData(OpStatus.Invalid, 0, 0, 0, 0, 1, true, true)]
    [InlineData(OpStatus.Fault, 0, 0, 0, 0, 1, true, true)]
    [InlineData(OpStatus.Stale, 0, 0, 0, 0, 1, true, true)]
    [InlineData(OpStatus.Unauthorized, 0, 0, 0, 0, 1, true, true)]
    [InlineData(OpStatus.RateLimited, 0, 0, 0, 0, 1, true, true)]
    public async Task EachAnswer_IsCounted_AndOnlyWhatCanBeAskedAgainStaysChosen(
        OpStatus status, int deleted, int gone, int refused, int held, int unreached, bool onPage, bool chosen)
    {
        LibraryFileSnapshot file = LibraryData.File();
        _answer = ids => Task.FromResult(All(ids, status));
        FileLibraryScreen screen = await this.ShownAsync([file]).ConfigureAwait(true);
        await this.FinishAsync(this.StartAsync(screen)).ConfigureAwait(true);

        LibraryDeletionRun run = screen.Run;
        Assert.Equal((deleted, gone, refused, held, unreached), (run.Deleted, run.AlreadyGone, run.Refused, run.Held, run.Unreached));
        Assert.Equal(onPage, screen.Files.Count == 1);
        Assert.Equal(chosen, screen.Choice.Has(file.ObjectId));
        Assert.Equal(status == OpStatus.Unavailable ? 2 : 1, _sent.Count);
        Assert.Equal(LibraryRunEnd.Finished, run.End);
    }

    [Fact]
    public async Task MixedAnswers_AreAddedUp_AndOnlyWhatWasNotReachedIsAskedOnceMore()
    {
        LibraryFileSnapshot[] files = Files(22);
        OpStatus[] first = [OpStatus.Ok, OpStatus.NotFound, OpStatus.Forbidden, OpStatus.Conflict, OpStatus.Unavailable];
        _answer = ids => Task.FromResult(new LibraryDeletionSnapshot(
            OpStatus.Ok,
            [.. ids.Select(id => new LibraryDeletionItemSnapshot(
                id,
                _sent.Count == 3 ? OpStatus.Ok : Array.FindIndex(files, f => f.ObjectId == id) is var at && at < first.Length ? first[at] : OpStatus.Ok))],
            2,
            1000,
            _sent.Count == 2));
        FileLibraryScreen screen = await this.ShownAsync(files).ConfigureAwait(true);
        await this.FinishAsync(this.StartAsync(screen)).ConfigureAwait(true);

        LibraryDeletionRun run = screen.Run;
        Assert.Equal([files[4].ObjectId], _sent[2].Ids);
        Assert.Equal((19, 1, 1, 1, 0), (run.Deleted, run.AlreadyGone, run.Refused, run.Held, run.Unreached));
        Assert.Equal((6, 3000L, true), (run.CopiesDeleted, run.FreedBytes, run.KeptElsewhere));
        Assert.Equal([files[2].ObjectId, files[3].ObjectId], screen.Files.Select(static f => f.ObjectId));
        Assert.Equal(1, screen.Choice.Count);
    }

    [Fact]
    public async Task TheLimitOfTheHour_EndsTheRun_AndWhatWasDoneIsKept()
    {
        _answer = ids => Task.FromResult(_sent.Count == 1
            ? All(ids, OpStatus.Ok)
            : new LibraryDeletionSnapshot(
                OpStatus.RateLimited,
                [.. ids.Select(static (id, i) => new LibraryDeletionItemSnapshot(id, i < 5 ? OpStatus.Ok : OpStatus.Unavailable))],
                0,
                10,
                false));
        FileLibraryScreen screen = await this.ShownAsync(Files(60)).ConfigureAwait(true);
        await this.FinishAsync(this.StartAsync(screen)).ConfigureAwait(true);

        Assert.Equal(2, _sent.Count);
        Assert.Equal((25, 35, LibraryRunEnd.HourLimit), (screen.Run.Deleted, screen.Run.Unreached, screen.Run.End!.Value));
        Assert.Equal(35, screen.Choice.Count);
    }

    [Fact]
    public async Task APacketTheServerTurnedAwayAsTooFast_IsAskedOnceMore_AndIsNotTheLimitOfTheHour()
    {
        _answer = ids => _sent.Count == 1
            ? Task.FromException<LibraryDeletionSnapshot>(new RequestRejectedException(ProtocolReason.RATE_LIMITED, ProtocolAdvice.BACKOFF_RETRY, 0x6016, 1, TimeSpan.Zero, 0))
            : Task.FromResult(All(ids, OpStatus.Ok));
        FileLibraryScreen screen = await this.ShownAsync(Files(1)).ConfigureAwait(true);
        await this.FinishAsync(this.StartAsync(screen)).ConfigureAwait(true);

        Assert.Equal((2, 1, LibraryRunEnd.Finished), (_sent.Count, screen.Run.Deleted, screen.Run.End!.Value));
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, LibraryRunEnd.NoRight)]
    [InlineData(OpStatus.Unauthorized, LibraryRunEnd.Session)]
    [InlineData(OpStatus.Fault, LibraryRunEnd.Failed)]
    public async Task ARefusedReply_EndsTheRun(OpStatus status, LibraryRunEnd end)
    {
        _answer = _ => Task.FromResult(new LibraryDeletionSnapshot(status, [], 0, 0, false));
        FileLibraryScreen screen = await this.ShownAsync(Files(45)).ConfigureAwait(true);
        await this.FinishAsync(this.StartAsync(screen)).ConfigureAwait(true);

        Assert.Equal((1, end, 45), (_sent.Count, screen.Run.End!.Value, screen.Run.Unreached));
    }

    [Theory]
    [InlineData("stop", LibraryRunEnd.Stopped)]
    [InlineData("offline", LibraryRunEnd.ConnectionLost)]
    [InlineData("abort", LibraryRunEnd.ConnectionLost)]
    [InlineData("right", LibraryRunEnd.NoRight)]
    public async Task StopALostConnectionOrALostRight_EndTheRunAfterThePacketOnItsWay(string how, LibraryRunEnd end)
    {
        TaskCompletionSource<LibraryDeletionSnapshot> held = new();
        _answer = _ => held.Task;
        LibraryFileSnapshot[] files = Files(45);
        FileLibraryScreen screen = await this.ShownAsync(files).ConfigureAwait(true);
        Task run = this.StartAsync(screen);

        if (how == "stop")
        {
            screen.Run.Stop();
        }
        else if (how == "offline")
        {
            _offline = true;
        }
        else if (how == "abort")
        {
            screen.Run.Abort(LibraryRunEnd.ConnectionLost);
        }
        else
        {
            _ = _rights.Remove(AdminPermissions.FileLibraryDelete);
        }

        held.SetResult(All(_sent[0].Ids, OpStatus.Ok));
        await this.FinishAsync(run).ConfigureAwait(true);

        _ = Assert.Single(_sent);
        Assert.Equal((20, 25, end), (screen.Run.Deleted, screen.Run.Unreached, screen.Run.End!.Value));
        Assert.Equal(25, screen.Files.Count);
    }

    [Fact]
    public async Task ARequestWithoutAnAnswer_EndsTheRun_AndIsNotSentAgain()
    {
        _answer = ids => _sent.Count == 2 ? Task.FromException<LibraryDeletionSnapshot>(new TimeoutException()) : Task.FromResult(All(ids, OpStatus.Ok));
        FileLibraryScreen screen = await this.ShownAsync(Files(60)).ConfigureAwait(true);
        await this.FinishAsync(this.StartAsync(screen)).ConfigureAwait(true);

        Assert.Equal((2, 20, 40, LibraryRunEnd.ConnectionLost), (_sent.Count, screen.Run.Deleted, screen.Run.Unreached, screen.Run.End!.Value));
    }

    [Theory]
    [InlineData("filter")]
    [InlineData("leave")]
    public async Task AnotherFilterOrLeaving_EmptiesTheChoice_AndSendsNoFurtherPacket(string how)
    {
        TaskCompletionSource<LibraryDeletionSnapshot> held = new();
        _answer = _ => held.Task;
        FileLibraryScreen screen = await this.ShownAsync(Files(45)).ConfigureAwait(true);
        Task run = this.StartAsync(screen);

        if (how == "filter")
        {
            await screen.ShowAsync(new LibraryFilter { Kind = LibraryFileKind.Video }).ConfigureAwait(true);
        }
        else
        {
            screen.Forget();
        }

        Assert.Equal(0, screen.Choice.Count);
        held.SetResult(All(_sent[0].Ids, OpStatus.Ok));
        await this.FinishAsync(run).ConfigureAwait(true);

        _ = Assert.Single(_sent);
        Assert.Equal(how == "filter" ? LibraryRunEnd.Stopped : null, screen.Run.End);
        Assert.Equal(how == "filter", screen.Deletion is not null);
    }

    [Fact]
    public async Task ASecondPressWhileItRuns_SendsNothingMore()
    {
        TaskCompletionSource<LibraryDeletionSnapshot> held = new();
        _answer = _ => held.Task;
        FileLibraryScreen screen = await this.ShownAsync(Files(2)).ConfigureAwait(true);
        Task run = this.StartAsync(screen);

        Task second = screen.ConfirmDeleteAsync();
        held.SetResult(All(_sent[0].Ids, OpStatus.Ok));
        await this.FinishAsync(run).ConfigureAwait(true);
        await second.ConfigureAwait(true);
        await screen.ConfirmDeleteAsync().ConfigureAwait(true);

        _ = Assert.Single(_sent);
    }

    [Fact]
    public async Task AFileAHandledReplyLeavesOut_IsNotSentAgain()
    {
        _answer = static _ => Task.FromResult(new LibraryDeletionSnapshot(OpStatus.Ok, [], 0, 0, false));
        FileLibraryScreen screen = await this.ShownAsync(Files(1)).ConfigureAwait(true);
        await this.FinishAsync(this.StartAsync(screen)).ConfigureAwait(true);

        _ = Assert.Single(_sent);
        Assert.Equal((1, LibraryRunEnd.Finished), (screen.Run.Unreached, screen.Run.End!.Value));
    }

    [Fact]
    public async Task TheAnswerOfADroppedRun_ChangesNothingOfTheNextOne()
    {
        TaskCompletionSource<LibraryDeletionSnapshot> old = new();
        TaskCompletionSource<LibraryDeletionSnapshot> next = new();
        _answer = _ => _sent.Count == 1 ? old.Task : next.Task;
        FileLibraryScreen screen = await this.ShownAsync(Files(2)).ConfigureAwait(true);
        Task first = this.StartAsync(screen);
        screen.DropDeletion();
        Task second = this.StartAsync(screen);
        _time.Advance(LibraryDeletionRun.Interval);
        while (_sent.Count < 2)
        {
            await Task.Yield();
        }

        old.SetResult(All(_sent[0].Ids, OpStatus.Ok));
        await this.FinishAsync(first).ConfigureAwait(true);

        LibraryDeletionRun run = screen.Run;
        Assert.Equal((0, 2, true), (run.Deleted, run.Unreached, run.IsRunning));
        Assert.Null(run.End);
        Assert.Equal((2, 2), (screen.Files.Count, screen.Choice.Count));

        next.SetResult(All(_sent[1].Ids, OpStatus.Conflict));
        await this.FinishAsync(second).ConfigureAwait(true);
        Assert.Equal((0, 2, LibraryRunEnd.Finished), (run.Deleted, run.Held, run.End!.Value));
    }

    [Fact]
    public async Task APageThatArrivesLate_DoesNotBringADeletedFileBack_AndAnEmptiedPageReadsOn()
    {
        LibraryFileSnapshot one = LibraryData.File();
        LibraryFileSnapshot two = LibraryData.File();
        List<LibraryQuery> asked = [];
        TaskCompletionSource<LibraryPageSnapshot> late = new();
        FileLibraryScreen screen = await this.ShownAsync([one]).ConfigureAwait(true);
        _ = _client.ListAsync(default!, default).ReturnsForAnyArgs(call =>
        {
            asked.Add(call.ArgAt<LibraryQuery>(0));
            return asked.Count == 1 ? Task.FromResult(LibraryData.Page(true, one)) : late.Task;
        });
        await screen.ShowAsync(new LibraryFilter()).ConfigureAwait(true);

        Task run = this.StartAsync(screen);
        late.SetResult(LibraryData.Page(false, one, two));
        await this.FinishAsync(run).ConfigureAwait(true);

        Assert.Null(asked[1].After);
        Assert.Equal([two.ObjectId], screen.Files.Select(static f => f.ObjectId));
    }

    [Fact]
    public async Task TheFiguresAreReadAgain_OnceAfterTheRun()
    {
        FileLibraryScreen screen = await this.ShownAsync(Files(45)).ConfigureAwait(true);
        await this.FinishAsync(this.StartAsync(screen)).ConfigureAwait(true);

        _ = await _client.Received(1).GetFiguresAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, -1)]
    public async Task DeletingTheOpenFile_ShowsTheNextOne_OrClosesAtTheEnd(int open, int then)
    {
        LibraryFileSnapshot[] files = Files(2);
        FileLibraryScreen screen = await this.ShownAsync(files).ConfigureAwait(true);
        await screen.OpenAsync(files[open]).ConfigureAwait(true);
        screen.AskDeleteOpen();

        await this.FinishAsync(screen.ConfirmDeleteAsync()).ConfigureAwait(true);

        Assert.Equal([files[open].ObjectId], Assert.Single(_sent).Ids);
        Assert.Equal(then < 0 ? null : files[then].ObjectId, screen.Selected?.ObjectId);
    }

    private static LibraryFileSnapshot[] Files(int count) => [.. Enumerable.Range(0, count).Select(static _ => LibraryData.File())];

    private static LibraryDeletionSnapshot All(Guid[] ids, OpStatus status)
        => new(OpStatus.Ok, [.. ids.Select(id => new LibraryDeletionItemSnapshot(id, status))], 0, 0, false);

    // Confirms a question about every file on the page.
    private Task StartAsync(FileLibraryScreen screen)
    {
        screen.ChooseAll();
        screen.AskDelete();
        screen.TypedNumber = screen.Deletion!.Files.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return screen.ConfirmDeleteAsync();
    }

    private async Task FinishAsync(Task run)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(10));
        while (!run.IsCompleted)
        {
            limit.Token.ThrowIfCancellationRequested();
            _time.Advance(LibraryDeletionRun.Interval);
            await Task.Yield();
        }

        await run.ConfigureAwait(true);
    }

    private async Task<FileLibraryScreen> ShownAsync(LibraryFileSnapshot[] files)
    {
        _ = _client.ListAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(LibraryData.Page(false, files)));
        FileLibraryScreen screen = new(
            () => _client, _rights.Contains, new FakeLibraryScript(), new StorageOptions { Origin = LibraryData.Store }, _time, TimeZoneInfo.Utc, () => _offline);
        await screen.ShowAsync(new LibraryFilter()).ConfigureAwait(true);
        return screen;
    }
}
