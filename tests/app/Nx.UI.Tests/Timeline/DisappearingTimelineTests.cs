// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Rooms;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>A disappearing message leaves every timeline when its time is up, with no push and no reload.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class DisappearingTimelineTests
{
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000e003");
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    [SingleThreadFact]
    public async Task OpenRoom_EachRowLeavesAtItsOwnEnd_AndARowWithoutOneStays()
    {
        ChatMessageItem stays = Row(1);
        ChatMessageItem early = Row(2, endsAfter: 60);
        ChatMessageItem late = Row(3, endsAfter: 120);
        Scene scene = await Scene.OpenAsync([stays, early, late]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 2).ConfigureAwait(true);
        Assert.Equal([stays.MessageId, late.MessageId], scene.Shown());

        await scene.AdvanceUntilAsync(60, () => scene.Shown().Length == 1).ConfigureAwait(true);
        Assert.Equal([stays.MessageId], scene.Shown());
        Assert.Equal([stays.MessageId], scene.Held(s_first));
    }

    [SingleThreadFact]
    public async Task AfterATickWithTwoEnds_TheTimerWaitsForTheSecond_AndNoneIsLeftAfterIt()
    {
        ChatMessageItem stays = Row(1);
        Scene scene = await Scene.OpenAsync([stays, Row(2, endsAfter: 60), Row(3, endsAfter: 120)]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 2).ConfigureAwait(true);

        // One timer, at the longest wait of this check, not the one-second wait of an end already handled.
        Assert.Equal(1, scene.Time.ShortTimers);
        Assert.Equal(TimeSpan.FromSeconds(5), scene.Time.LastShortWait);

        await scene.AdvanceUntilAsync(60, () => scene.Shown().Length == 1).ConfigureAwait(true);

        Assert.Equal([stays.MessageId], scene.Held(s_first));
        Assert.Equal(0, scene.Time.ShortTimers);
    }

    [SingleThreadFact]
    public async Task LoadedRoomThatIsNotOpen_LosesTheRow_AndItsListPreview()
    {
        ChatMessageItem stays = Row(1) with { Body = "còn lại" };
        ChatMessageItem ends = Row(2, endsAfter: 60) with { Body = "bí mật" };
        Scene scene = await Scene.OpenAsync([stays, ends]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Raise(ends);
        await scene.Vm.SelectRoomAsync(s_second).ConfigureAwait(true);
        Assert.Equal([stays.MessageId, ends.MessageId], scene.Held(s_first));

        await scene.AdvanceUntilAsync(61, () => scene.Held(s_first).Length == 1).ConfigureAwait(true);

        Assert.Equal([stays.MessageId], scene.Held(s_first));
        Assert.Contains("còn lại", scene.Preview(s_first), StringComparison.Ordinal);
    }

    [SingleThreadFact]
    public async Task RowThisDeviceSent_LeavesByTheRoomsSetting_UnlessItWasHeldBeforeTheSetting()
    {
        ChatMessageItem sent = Row(2) with { IsMine = true, DeliveryState = MessageDeliveryState.Sent };
        Scene scene = await Scene.OpenAsync([Row(1)], disappearingSeconds: 60).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Raise(sent);

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);

        Assert.DoesNotContain(sent.MessageId, scene.Held(s_first));
    }

    [SingleThreadFact]
    public async Task KeptMessage_LeavesAndIsRemovedFromTheDevice()
    {
        ChatMessageItem stays = Row(1);
        Scene scene = await Scene.OpenAsync([stays], disappearingSeconds: 60).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Session.SendMessageAsync(default, default, default!, default, default, default!, default, default!, default)
            .ThrowsAsyncForAnyArgs(new TimeoutException());
        scene.Vm.MessageComposer.ComposerText = "chưa gửi được";
        await scene.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(2, scene.Held(s_first).Length);
        Guid kept = scene.Held(s_first)[1];

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);

        Assert.Equal([stays.MessageId], scene.Held(s_first));
        await scene.Session.Received().RemoveKeptMessageAsync(s_first, kept, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task Timer_IsArmedOnlyWhileALoadedRowCanEnd()
    {
        Scene scene = await Scene.OpenAsync([Row(1)]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        Assert.Equal(0, scene.Time.ShortTimers);

        scene.Raise(Row(2, endsAfter: 60));
        Assert.Equal(1, scene.Time.ShortTimers);

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);
        Assert.Equal(0, scene.Time.ShortTimers);
    }

    [SingleThreadFact]
    public async Task ClockThatJumps_IsNoticedWithinSeconds()
    {
        ChatMessageItem ends = Row(2, endsAfter: 3600);
        Scene scene = await Scene.OpenAsync([Row(1), ends]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        // The clock moves, as after a sleep, and no timer is told.
        scene.Time.Jump = TimeSpan.FromHours(2);
        await scene.AdvanceUntilAsync(6, () => scene.Shown().Length == 1).ConfigureAwait(true);

        Assert.DoesNotContain(ends.MessageId, scene.Held(s_first));
    }

    [SingleThreadFact]
    public async Task ClockThatJumps_IsNoticedAtTheNextActivity()
    {
        ChatMessageItem ends = Row(2, endsAfter: 3600);
        Scene scene = await Scene.OpenAsync([Row(1), ends]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Time.Jump = TimeSpan.FromHours(2);

        ChatMessageItem pushed = Row(3);
        scene.Raise(pushed);

        Assert.DoesNotContain(ends.MessageId, scene.Shown());
        Assert.Contains(pushed.MessageId, scene.Shown());
    }

    [SingleThreadFact]
    public async Task PushThatBringsAnEndedMessageAgain_DoesNotShowIt()
    {
        ChatMessageItem ends = Row(2, endsAfter: 60);
        Scene scene = await Scene.OpenAsync([Row(1), ends]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);

        scene.Raise(ends with { IsEdited = true, ModSeq = 9 });

        Assert.DoesNotContain(ends.MessageId, scene.Shown());
        Assert.DoesNotContain(ends.MessageId, scene.Held(s_first));
    }

    [SingleThreadFact]
    public async Task LoadThatRunsWhileTheRowEnds_DoesNotBringItBack()
    {
        ChatMessageItem stays = Row(1);
        ChatMessageItem ends = Row(2, endsAfter: 60);
        Scene scene = await Scene.OpenAsync([stays, ends]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = new();
        _ = scene.Session.LoadMessagesAsync(s_first, Arg.Any<CancellationToken>()).Returns(answer.Task);
        Task reload = scene.Vm.SyncWorkspaceAsync();

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);
        answer.SetResult([stays, ends]);
        await reload.ConfigureAwait(true);

        Assert.Equal([stays.MessageId], scene.Shown());
        Assert.Equal([stays.MessageId], scene.Held(s_first));
    }

    [SingleThreadFact]
    public async Task QuotePinnedBarAndOpenReply_LoseTheEndedText()
    {
        ChatMessageItem ends = Row(1, endsAfter: 60) with { Body = "bí mật" };
        ChatMessageItem reply = Row(2) with { QuoteReply = new QuoteReplyPreview(ends.MessageId, "An", "bí mật") };
        Scene scene = await Scene.OpenAsync([ends, reply], pinned: ends).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        Assert.True(scene.Vm.Room.HasPinnedBanner);
        scene.Entries().Single(m => m.MessageId == ends.MessageId).ReplyCommand.Execute(null);
        scene.Vm.MessageComposer.ComposerText = "trả lời";

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);

        Assert.False(scene.Vm.Room.HasPinnedBanner);
        Assert.Equal(Guid.Empty, scene.Vm.Room.PinnedBannerMessageId);
        MessageEntryViewModel left = scene.Entries().Single();
        Assert.Equal(scene.Loc.Get("QuoteOriginalSnippetFallback"), left.QuoteSnippet);
        Assert.Equal(scene.Loc.Get("QuoteOriginalSnippetFallback"), scene.Vm.MessageComposer.QuoteReplySnippet);
        Assert.True(scene.Vm.MessageComposer.HasActiveQuoteReply);
        Assert.Equal("trả lời", scene.Vm.MessageComposer.ComposerText);
    }

    [SingleThreadFact]
    public async Task ReplyDraftOfAnotherRoom_LosesTheQuotedText_AlsoOnThisDevice()
    {
        ChatMessageItem ends = Row(1, endsAfter: 60) with { Body = "bí mật" };
        Scene scene = await Scene.OpenAsync([ends]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Entries().Single(m => m.MessageId == ends.MessageId).ReplyCommand.Execute(null);
        await scene.Vm.SelectRoomAsync(s_second).ConfigureAwait(true);

        await scene.AdvanceUntilAsync(61, () => scene.Held(s_first).Length == 0).ConfigureAwait(true);

        string neutral = scene.Loc.Get("QuoteOriginalSnippetFallback");
        await scene.Session.Received().SaveDraftAsync(
            s_first,
            Arg.Is<RoomDraftState?>(d => d != null && d.QuoteReply != null && d.QuoteReply.Snippet == neutral),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await scene.Vm.SelectRoomAsync(s_first).ConfigureAwait(true);
        Assert.Equal(neutral, scene.Vm.MessageComposer.QuoteReplySnippet);
    }

    [SingleThreadFact]
    public async Task FilesAndPicturesOfAnEndedMessage_LeaveEveryScreen()
    {
        Guid objectId = Guid.CreateVersion7();
        ChatMessageItem picture = Row(1, endsAfter: 60) with
        {
            Attachment = ChatAttachmentPreview.Create(objectId, "anh.png", "image/png", 3, [1, 2, 3], 10, 10),
        };
        Scene scene = await Scene.OpenAsync([picture, Row(2)]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.MessageTimeline.SharedMedia.Rebuild(s_first);
        _ = Assert.Single(scene.Vm.MessageTimeline.SharedMedia.PhotosVideos);
        scene.Vm.MessageTimeline.OpenPhotoViewer(picture.MessageId);
        Assert.True(scene.Vm.MessageTimeline.PhotoViewer.IsOpen);
        scene.Vm.MessageTimeline.MessageDetails.Show(picture);

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);

        Assert.Empty(scene.Vm.MessageTimeline.SharedMedia.PhotosVideos);
        Assert.False(scene.Vm.MessageTimeline.PhotoViewer.IsOpen);
        Assert.False(scene.Vm.MessageTimeline.MessageDetails.IsOpen);
        Assert.Equal(string.Empty, scene.Vm.MessageTimeline.MessageDetails.Body);
        Assert.Equal(string.Empty, scene.Vm.MessageTimeline.MessageDetails.SenderName);
    }

    [SingleThreadFact]
    public async Task SearchResultsOfTheRoom_DropTheEndedHit_HeldOrNot()
    {
        ChatMessageItem notHeld = Row(1, endsAfter: 60) with { Body = "báo cáo cũ" };
        ChatMessageItem stays = Row(2) with { Body = "báo cáo mới" };
        Scene scene = await Scene.OpenAsync([stays]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [notHeld, stays])));
        scene.Vm.MessageTimeline.InChatSearch.Query = "báo cáo";
        await scene.Vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(2, scene.Vm.MessageTimeline.InChatSearch.Results.Count);

        await scene.AdvanceUntilAsync(61, () => scene.Vm.MessageTimeline.InChatSearch.Results.Count == 1).ConfigureAwait(true);

        Assert.Equal(stays.MessageId, scene.Vm.MessageTimeline.InChatSearch.Results.Single().MessageId);
    }

    // The hits a failed next page left behind end: the line stays, and "nothing found" does not join it.
    [SingleThreadFact]
    public async Task SearchResultsAllEndedAfterAFailedNextPage_SayNothingAboutWhatWasFound()
    {
        Scene scene = await Scene.OpenAsync([Row(100)]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        ChatMessageItem[] page = [.. Enumerable.Range(1, RoomInChatSearchViewModel.PageSize).Select(i => Row(i, endsAfter: 60) with { Body = "báo cáo" })];
        _ = scene.Session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(
                Task.FromResult(new MessageSearchPage(OpStatus.Ok, page)),
                Task.FromResult(new MessageSearchPage(OpStatus.Fault, [])));
        RoomInChatSearchViewModel search = scene.Vm.MessageTimeline.InChatSearch;
        search.Query = "báo cáo";
        await search.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        await search.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.True(search.HasFailed);

        await scene.AdvanceUntilAsync(61, () => search.Results.Count == 0).ConfigureAwait(true);

        Assert.False(search.HasNoResults);
        Assert.True(search.HasFailed);
    }

    // The hits shown end while the next page is asked for, and that page fails: the error is the only answer.
    [SingleThreadFact]
    public async Task SearchResultsAllEndedWhileTheNextPageFails_SayOnlyThatItFailed()
    {
        Scene scene = await Scene.OpenAsync([Row(100)]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        ChatMessageItem[] page = [.. Enumerable.Range(1, RoomInChatSearchViewModel.PageSize).Select(i => Row(i, endsAfter: 60) with { Body = "báo cáo" })];
        TaskCompletionSource<MessageSearchPage> next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = scene.Session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new MessageSearchPage(OpStatus.Ok, page)), next.Task);
        RoomInChatSearchViewModel search = scene.Vm.MessageTimeline.InChatSearch;
        search.Query = "báo cáo";
        await search.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        Task loading = search.LoadMoreCommand.ExecuteAsync(null);
        await scene.AdvanceUntilAsync(61, () => search.Results.Count == 0).ConfigureAwait(true);
        // More pages can be asked for, so nothing is said about what was found.
        Assert.False(search.HasNoResults);

        next.SetResult(new MessageSearchPage(OpStatus.Fault, []));
        await loading.ConfigureAwait(true);

        Assert.True(search.HasFailed);
        Assert.False(search.HasNoResults);
    }

    [SingleThreadFact]
    public async Task FileOfAnEndedMessage_IsNeitherOpenedNorSaved_ByACommandStillHeld()
    {
        ChatMessageItem file = FileRow(1, "bao-cao.pdf", "application/pdf", endsAfter: 60);
        Scene scene = await Scene.OpenAsync([file, Row(2)]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Session.DownloadObjectBytesAsync(default, default).ReturnsForAnyArgs(Task.FromResult<byte[]?>([1, 2, 3]));
        MessageEntryViewModel card = scene.Entries().Single(m => m.MessageId == file.MessageId);
        scene.Vm.MessageTimeline.SharedMedia.Rebuild(s_first);
        SharedMediaEntryViewModel shared = scene.Vm.MessageTimeline.SharedMedia.Files.Single();

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);
        card.DownloadAttachmentCommand!.Execute(null);
        card.OpenAttachmentCommand!.Execute(null);
        shared.DownloadCommand.Execute(null);

        Assert.Empty(scene.Picker.SavedFiles);
        Assert.Empty(scene.Picker.SavedToDownloads);
        Assert.Empty(scene.Picker.OpenedFiles);
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadThatRunsWhileTheRowEnds_WritesNothing(bool open)
    {
        ChatMessageItem file = FileRow(1, "bao-cao.pdf", "application/pdf", endsAfter: 60);
        Scene scene = await Scene.OpenAsync([file, Row(2)]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<byte[]?> bytes = new();
        _ = scene.Session.DownloadObjectBytesAsync(default, default).ReturnsForAnyArgs(bytes.Task);
        MessageEntryViewModel card = scene.Entries().Single(m => m.MessageId == file.MessageId);
        Task running = ((IAsyncRelayCommand)(open ? card.OpenAttachmentCommand! : card.DownloadAttachmentCommand!)).ExecuteAsync(null);

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);
        bytes.SetResult([1, 2, 3]);
        await running.ConfigureAwait(true);

        Assert.Empty(scene.Picker.SavedFiles);
        Assert.Empty(scene.Picker.SavedToDownloads);
        Assert.Empty(scene.Picker.OpenedFiles);
    }

    [SingleThreadFact]
    public async Task VideoOfAnEndedMessage_IsNotOpened()
    {
        ChatMessageItem video = FileRow(1, "phim.mp4", "video/mp4", endsAfter: 60);
        IVideoPlaybackService player = Substitute.For<IVideoPlaybackService>();
        Scene scene = await Scene.OpenAsync([video, Row(2)], player: player).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Session.DownloadObjectBytesAsync(default, default).ReturnsForAnyArgs(Task.FromResult<byte[]?>([1, 2, 3]));
        MessageEntryViewModel card = scene.Entries().Single(m => m.MessageId == video.MessageId);

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);
        await card.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await player.DidNotReceiveWithAnyArgs().OpenAsync(default, default!, default!).ConfigureAwait(true);
    }

    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnsentForwardThatEnds_LeavesTheSourceFileUsable(bool sourceStillLoaded)
    {
        ChatMessageItem source = FileRow(1, "bao-cao.pdf", "application/pdf");
        Scene scene = await Scene.OpenAsync([source], secondDisappearingSeconds: 60).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Session.DownloadObjectBytesAsync(default, default).ReturnsForAnyArgs(Task.FromResult<byte[]?>([1, 2, 3]));
        _ = scene.Session.ForwardAttachmentMessageAsync(default, default, default!, default!, default)
            .ThrowsAsyncForAnyArgs(new TimeoutException());
        scene.Entries().Single().ShareCommand.Execute(null);
        scene.Vm.MessageTimeline.ShareModal.FilteredTargets.Single(t => t.RoomId == s_second).IsSelected = true;
        await scene.Vm.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);
        _ = Assert.Single(scene.Held(s_second));

        MessageEntryViewModel original = scene.Entries().Single();
        if (!sourceStillLoaded)
        {
            scene.Forget(s_first);
        }

        await scene.AdvanceUntilAsync(61, () => scene.Held(s_second).Length == 0).ConfigureAwait(true);
        original.DownloadAttachmentCommand!.Execute(null);
        original.OpenAttachmentCommand!.Execute(null);

        _ = Assert.Single(scene.Picker.SavedFiles);
        _ = Assert.Single(scene.Picker.OpenedFiles);
    }

    [SingleThreadFact]
    public async Task FileThatAnotherRowStillHolds_StaysUsable()
    {
        ChatMessageItem ends = FileRow(1, "bao-cao.pdf", "application/pdf", endsAfter: 60);
        ChatMessageItem stays = Row(2) with { Attachment = ends.Attachment };
        Scene scene = await Scene.OpenAsync([ends, stays]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Session.DownloadObjectBytesAsync(default, default).ReturnsForAnyArgs(Task.FromResult<byte[]?>([1, 2, 3]));

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);
        scene.Entries().Single().DownloadAttachmentCommand!.Execute(null);

        _ = Assert.Single(scene.Picker.SavedFiles);
    }

    [SingleThreadFact]
    public async Task RowTheServerBringsBack_IsQuotedAndSavedAgain()
    {
        // Held by the room before it had the setting, so the end this device gave it was a guess.
        ChatMessageItem guessed = FileRow(2, "bao-cao.pdf", "application/pdf") with { DeliveryState = MessageDeliveryState.Sent, Body = "còn đây" };
        ChatMessageItem reply = Row(3) with { QuoteReply = new QuoteReplyPreview(guessed.MessageId, "An", "còn đây") };
        Scene scene = await Scene.OpenAsync([Row(1), guessed, reply], disappearingSeconds: 60).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Session.DownloadObjectBytesAsync(default, default).ReturnsForAnyArgs(Task.FromResult<byte[]?>([1, 2, 3]));
        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 2).ConfigureAwait(true);

        scene.Raise(guessed with { DeliveryState = MessageDeliveryState.Seen, ModSeq = 9 });

        // A reply that arrives now keeps its quoted text: the id is no longer remembered as ended.
        scene.Raise(Row(4) with { QuoteReply = reply.QuoteReply });

        Assert.Equal("còn đây", scene.Rows(s_first).Single(static m => m.RoomSeq == 4).QuoteReply!.Snippet);
        Assert.Equal("còn đây", scene.Entries().Single(m => m.MessageId == reply.MessageId).QuoteSnippet);
        scene.Entries().Single(m => m.MessageId == guessed.MessageId).DownloadAttachmentCommand!.Execute(null);
        _ = Assert.Single(scene.Picker.SavedFiles);
    }

    [SingleThreadFact]
    public async Task SidebarHitOfAnEndedMessage_Leaves()
    {
        ChatMessageItem ends = Row(1, endsAfter: 60) with { Body = "báo cáo cũ" };
        ChatMessageItem stays = Row(2) with { Body = "báo cáo mới" };
        Scene scene = await Scene.OpenAsync([ends, stays]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        _ = scene.Session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [ends, stays])));
        SidebarMessageSearchViewModel search = scene.Vm.ConversationList.MessageSearch;
        search.SetQuery("báo cáo");
        scene.Time.Advance(SidebarMessageSearchViewModel.Debounce);
        await search.Settled.ConfigureAwait(true);
        Assert.Equal(2, search.Results.Count);

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);

        Assert.Equal(stays.MessageId, Assert.Single(search.Results).MessageId);
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DialogOnAnEndedMessage_Closes(bool recall)
    {
        ChatMessageItem ends = Row(1, endsAfter: 60) with { IsMine = true };
        Scene scene = await Scene.OpenAsync([ends, Row(2)]).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        MessageActionsViewModel actions = scene.Vm.MessageTimeline.MessageActions;
        if (recall)
        {
            actions.BeginRecall(ends.MessageId);
        }
        else
        {
            actions.BeginEdit(ends);
        }

        Assert.True(recall ? actions.IsRecallOpen : actions.IsEditOpen);

        await scene.AdvanceUntilAsync(61, () => scene.Shown().Length == 1).ConfigureAwait(true);

        Assert.False(actions.IsEditOpen);
        Assert.False(actions.IsRecallOpen);
        Assert.Empty(actions.EditDraft);
    }

    [Fact]
    public async Task ReaderScrolledUp_StaysOnTheSameMessage_AndTheComposerIsLeftAlone()
    {
        List<ChatMessageItem> rows = [];
        for (int seq = 1; seq <= 60; seq++)
        {
            rows.Add(Row(seq, endsAfter: seq <= 5 || seq >= 58 ? 60 : 0) with { Body = "Tin " + seq });
        }

        Scene scene = await Scene.OpenAsync(rows);
        await ConversationViewHost.RunAsync(scene.Vm, async host =>
        {
            Avalonia.Controls.ListBox list = host.Find<Avalonia.Controls.ListBox>("TimelineListBox");
            Avalonia.Controls.ScrollViewer scroll = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(list)
                .OfType<Avalonia.Controls.ScrollViewer>().First();
            list.ScrollIntoView(29);
            host.Pump();
            scene.Vm.MessageTimeline.UpdateScrollAtBottom(false);
            scene.Vm.MessageComposer.ComposerText = "đang gõ";
            scene.Vm.MessageComposer.ComposerCaretIndex = 4;
            (Guid id, double top) = FirstInView(list, scroll);
            scene.Dispatcher.OnUiThread = true;

            await scene.AdvanceUntilAsync(61, () => scene.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count() == 52).ConfigureAwait(true);
            host.Pump();

            Assert.Equal(top, TopOf(list, scroll, id), 1.0);
            Assert.Equal("đang gõ", scene.Vm.MessageComposer.ComposerText);
            Assert.Equal(4, scene.Vm.MessageComposer.ComposerCaretIndex);
        });

        static (Guid, double) FirstInView(Avalonia.Controls.ListBox list, Avalonia.Controls.ScrollViewer scroll)
            => list.GetRealizedContainers()
                .Where(c => c.DataContext is MessageEntryViewModel)
                .Select(c => (((MessageEntryViewModel)c.DataContext!).MessageId, Avalonia.VisualExtensions.TranslatePoint(c, default, scroll)!.Value.Y))
                .Where(static at => at.Y >= 0)
                .OrderBy(static at => at.Y)
                .First();

        static double TopOf(Avalonia.Controls.ListBox list, Avalonia.Controls.ScrollViewer scroll, Guid id)
            => Avalonia.VisualExtensions.TranslatePoint(
                list.GetRealizedContainers().Single(c => (c.DataContext as MessageEntryViewModel)?.MessageId == id), default, scroll)!.Value.Y;
    }

    private static ChatMessageItem Row(long seq, int endsAfter = 0)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_first,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = Guid.Parse("01930000-0000-7000-8000-00000000e004"),
            SenderName = "An",
            Body = "m" + seq,
            DeliveryState = MessageDeliveryState.Seen,
            CreatedAtUtc = s_now,
            ExpiresAtUtc = endsAfter > 0 ? s_now.AddSeconds(endsAfter) : null,
        };

    private static ChatMessageItem FileRow(long seq, string name, string contentType, int endsAfter = 0)
        => Row(seq, endsAfter) with
        {
            Attachment = ChatAttachmentPreview.Create(Guid.CreateVersion7(), name, contentType, 3, null, 0, 0),
        };

    /// <summary>A clock that can move without its timers, and counts the armed timers of a few seconds.</summary>
    private sealed class Clock() : FakeTimeProvider(s_now)
    {
        private int _short;

        public TimeSpan Jump { get; set; }

        public int ShortTimers => Volatile.Read(ref _short);

        public TimeSpan LastShortWait { get; private set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + this.Jump;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime < TimeSpan.Zero || dueTime > TimeSpan.FromSeconds(5))
            {
                return timer;
            }

            this.LastShortWait = dueTime;
            _ = Interlocked.Increment(ref _short);
            return new Counted(timer, () => Interlocked.Decrement(ref _short));
        }

        private sealed class Counted(ITimer inner, Action disposed) : ITimer
        {
            private int _done;

            public bool Change(TimeSpan dueTime, TimeSpan period) => inner.Change(dueTime, period);

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _done, 1) == 0)
                {
                    disposed();
                }

                inner.Dispose();
            }

            public ValueTask DisposeAsync()
            {
                this.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>Runs posted work at once and says how often it did.</summary>
    private sealed class SignalingDispatcher : IUIDispatcher
    {
        // One post at a time, as on a UI thread: two timers due at the same moment resume on two pool threads.
        private readonly Lock _turn = new();

        public CountSignal Posts { get; } = new();

        // What a timer posts from background work waits until the test awaits.
        private readonly SingleThreadUIDispatcher? _thread = SingleThreadContext.OfCurrentThread is null ? null : new();

        // Reads between two posts, never in the middle of one.
        public bool Between(Func<bool> read)
        {
            lock (_turn)
            {
                return read();
            }
        }

        // Set where a view is bound: what a timer posts then runs on the headless thread.
        public bool OnUiThread { get; set; }

        public void Post(Action action)
        {
            void Run()
            {
                lock (_turn)
                {
                    action();
                }

                this.Posts.Increment();
            }

            if (this.OnUiThread && !Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(Run);
            }
            else if (_thread is not null)
            {
                _thread.Post(Run);
            }
            else
            {
                Run();
            }
        }

        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public Task InvokeAsync(Func<Task> action) => action();

        public bool CheckAccess() => true;
    }

    private sealed class Scene(IWorkspaceSession session, WorkspaceViewModel vm, Clock time, SignalingDispatcher dispatcher, LocalizationService loc, InMemoryFilePickerService picker) : IAsyncDisposable
    {
        public InMemoryFilePickerService Picker => picker;

        public IWorkspaceSession Session => session;

        public WorkspaceViewModel Vm => vm;

        public Clock Time => time;

        public SignalingDispatcher Dispatcher => dispatcher;

        public LocalizationService Loc => loc;

        public void Raise(ChatMessageItem message) => session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(message);

        public MessageEntryViewModel[] Entries() => [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];

        public Guid[] Shown() => [.. this.Entries().Select(static m => m.MessageId)];

        // The rows the workspace holds for a room, without opening it: opening would be an activity of its own.
        public Guid[] Held(Guid roomId) => [.. this.Rows(roomId).Select(static m => m.MessageId)];

        public IReadOnlyList<ChatMessageItem> Rows(Guid roomId)
        {
            object cache = typeof(WorkspaceViewModel).GetField("_cache", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!;
            return (IReadOnlyList<ChatMessageItem>)cache.GetType().GetMethod("CopyMessages")!.Invoke(cache, [roomId])!;
        }

        // Drops a room's held history, as closing or re-opening it does; rows already on screen stay with their commands.
        public void Forget(Guid roomId)
        {
            object cache = typeof(WorkspaceViewModel).GetField("_cache", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!;
            _ = cache.GetType().GetMethod("ForgetMessages")!.Invoke(cache, [roomId]);
        }

        public string Preview(Guid roomId) => vm.ConversationList.Conversations.Single(c => c.RoomId == roomId).PreviewText;

        /// <summary>Moves the clock, then waits for the posted checks until <paramref name="done"/> holds.</summary>
        public async Task AdvanceUntilAsync(int seconds, Func<bool> done)
        {
            int seen = dispatcher.Posts.Count;
            time.Advance(TimeSpan.FromSeconds(seconds));
            while (!dispatcher.Between(done))
            {
                await dispatcher.Posts.WaitAsync(++seen).ConfigureAwait(true);
            }
        }

        public ValueTask DisposeAsync() => vm.DisposeAsync();

        public static async Task<Scene> OpenAsync(IReadOnlyList<ChatMessageItem> rows, int disappearingSeconds = 0, ChatMessageItem? pinned = null,
            int secondDisappearingSeconds = 0, IVideoPlaybackService? player = null)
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
            ConversationRoomItem first = new()
            {
                RoomId = s_first,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "Phòng một",
                DisappearingSeconds = disappearingSeconds,
                LastSeq = 1,
                LastReadSeq = 1,
                LastActivityAtUtc = s_now,
                PinnedMessageId = pinned?.MessageId,
                PinnedMessagePreview = pinned?.Body,
            };
            ConversationRoomItem second = first with { RoomId = s_second, Title = "Phòng hai", DisappearingSeconds = secondDisappearingSeconds, PinnedMessageId = null, PinnedMessagePreview = null };
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([first, second]));
            _ = session.LoadMessagesAsync(s_first, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. rows]));
            _ = session.LoadMessagesAsync(s_second, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            LocalizationService loc = new();
            Clock time = new();
            SignalingDispatcher dispatcher = new();
            InMemoryFilePickerService picker = new();
            WorkspaceViewModel vm = new(session, dispatcher, loc, picker, time, videoPlayback: player);
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_first).ConfigureAwait(true);
            return new Scene(session, vm, time, dispatcher, loc, picker);
        }
    }
}
