// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using NSubstitute;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Pictures;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>Picture bytes leave memory when nobody looks at them, and come back from the device.</summary>
public sealed class PictureMemoryTests
{
    private static readonly Guid s_a = PictureScene.RoomId;
    private static readonly Guid s_b = PictureScene.OtherRoomId;
    private static readonly Guid s_c = PictureScene.ThirdRoomId;

    [SingleThreadFact]
    public async Task OverTheLimit_TheRoomShownLongestAgoLosesFirst_AndShowsItsPicturesWhenOpenedAgain()
    {
        List<ChatMessageItem> a = [];
        List<ChatMessageItem> b = [];
        List<ChatMessageItem> c = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(4000), s =>
        {
            a.AddRange([s.Stored(1, s_a), s.Stored(2, s_a)]);
            b.AddRange([s.Stored(1, s_b), s.Stored(2, s_b)]);
            c.AddRange([s.Stored(1, s_c), s.Stored(2, s_c)]);
        }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        // Shown longest ago is the third room, which is not the first of the list.
        await ShowAsync(scene, s_c, c).ConfigureAwait(true);
        await ShowAsync(scene, s_a, a).ConfigureAwait(true);
        await ShowAsync(scene, s_b, b).ConfigureAwait(true);
        await scene.ArrivedAsync(() => scene.HeldBytesOf([.. c]) == 0).ConfigureAwait(true);

        Assert.Equal(2000, scene.HeldBytesOf([.. a]));
        Assert.Equal(2000, scene.HeldBytesOf([.. b]));

        // Offline as well: the device has them.
        _ = ((ISessionConnectionWorkspaceSession)scene.Session).ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);
        await ShowAsync(scene, s_c, c).ConfigureAwait(true);
        await scene.ArrivedAsync(() => scene.HeldBytesOf([.. a]) == 0).ConfigureAwait(true);

        Assert.Equal(2000, scene.HeldBytesOf([.. b]));
        Assert.Equal(2000, scene.HeldBytesOf([.. c]));
        Assert.All(c, m => Assert.Equal(2, scene.DiskReadsOf(m)));
        Assert.Equal(0, scene.Downloads);
    }

    [SingleThreadFact]
    public async Task APictureReadAfterItsRoomWasLeft_CountsTowardsTheLimitToo()
    {
        ChatMessageItem message = null!;
        TaskCompletionSource read = new();
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s =>
        {
            message = s.Stored(1, s_b);
            s.DiskReady = read.Task;
        }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.Workspace.SelectRoomAsync(s_b).ConfigureAwait(true);
        await scene.Workspace.SelectRoomAsync(s_a).ConfigureAwait(true);

        read.SetResult();

        await scene.ArrivedAsync(() => scene.DiskReadsOf(message) == 1 && scene.HeldBytesOf(message) == 0).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task TheOpenRoom_LosesItsOldestPicturesOffScreen_WhichKeepTheirPlace()
    {
        List<ChatMessageItem> a = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(2000), s =>
            a.AddRange([s.Stored(1, s_a), s.Stored(2, s_a), s.Stored(3, s_a), s.Stored(4, s_a)])).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        // Reads come back in any order: only both older ones let go says that all four were read.
        await scene.ArrivedAsync(() => a.Take(2).All(m => scene.Row(m) is { AttachmentImageBytes: null, AttachmentImageWidth: 40 }))
            .ConfigureAwait(true);
        scene.Push(scene.Next(body: "chữ"));

        Assert.Null(scene.Row(a[0]).AttachmentImageBytes);
        Assert.NotNull(scene.Row(a[2]).AttachmentImageBytes);
        Assert.True(scene.Row(a[0]).ShowRenderedImagePreview);
        Assert.Equal((40, 30), (scene.Row(a[0]).AttachmentImageWidth, scene.Row(a[0]).AttachmentImageHeight));
        Assert.Equal(2000, scene.HeldBytesOf([.. a]));

        // A rebuild does not read again what was let go.
        Assert.Equal(1, scene.DiskReadsOf(a[0]));

        // On screen it is read again, and stays.
        scene.Row(a[0]).ShowPictureOnScreen(true);
        await scene.ArrivedAsync(() => scene.Row(a[0]).AttachmentImageBytes is not null && scene.Row(a[2]).AttachmentImageBytes is null)
            .ConfigureAwait(true);
        Assert.Equal(2, scene.DiskReadsOf(a[0]));
    }

    [SingleThreadFact]
    public async Task APictureWithNoStoredCopy_IsNeverLetGo()
    {
        ChatMessageItem stored = null!;
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s => stored = s.Stored(1, s_a)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        byte[] only = [1, 2, 3];
        ChatMessageItem pending = scene.Next(ChatAttachmentPreview.Create(Guid.Empty, "a.png", "image/png", 3, only));
        ChatMessageItem kept = scene.Next(ChatAttachmentPreview.Create(Guid.CreateVersion7(), "b.png", "image/png", 3, only)) with { IsKept = true };

        // Sent from here and stored: its bytes came with the message, not from a read.
        ChatMessageItem sent = scene.Next(ChatAttachmentPreview.Create(Guid.CreateVersion7(), "c.png", "image/png", 3, [1, 2, 3]));
        // Forwarded, refused or evicted: nothing on this device would give it back.
        ChatMessageItem elsewhere = scene.Next(ChatAttachmentPreview.Create(Guid.CreateVersion7(), "d.png", "image/png", 3, only));
        byte[] damaged = [0x89, 0x50, 0x4E, 0x47, 9];
        ChatMessageItem undecodable = scene.Next(ChatAttachmentPreview.Create(Guid.CreateVersion7(), "e.png", "image/png", 5, damaged));
        UndecodableImages.Add(damaged);
        scene.Cached[kept.Attachment!.ObjectId] = only;
        scene.Cached[sent.Attachment!.ObjectId] = [1, 2, 3];
        scene.Cached[undecodable.Attachment!.ObjectId] = damaged;
        scene.Push(pending);
        scene.Push(kept);
        scene.Push(elsewhere);
        scene.Push(undecodable);
        await LetGoAsync(scene, stored).ConfigureAwait(true);

        scene.Push(sent);
        await scene.ArrivedAsync(() => scene.Row(sent).AttachmentImageBytes is null).ConfigureAwait(true);

        Assert.Same(only, scene.Row(pending).AttachmentImageBytes);
        Assert.Same(only, scene.Row(kept).AttachmentImageBytes);
        Assert.Same(only, scene.Row(elsewhere).AttachmentImageBytes);
        Assert.Same(damaged, scene.Row(undecodable).AttachmentImageBytes);
    }

    [SingleThreadFact]
    public async Task ThePanelsTiles_CountAsOnScreen()
    {
        List<ChatMessageItem> a = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s => a.AddRange([s.Stored(1, s_a)])).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await LetGoAsync(scene, a[0]).ConfigureAwait(true);

        // A panel on another section shows no tile; opened or turned to them, it gets the picture that was let go.
        scene.Workspace.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
        // Opening shows the overview for a moment, which reads the picture once; it is let go again.
        await scene.ArrivedAsync(() => scene.DiskReadsOf(a[0]) == 2 && scene.HeldBytesOf(a[0]) == 0).ConfigureAwait(true);
        scene.Workspace.Room.DetailsDrawer.BackCommand.Execute(null);
        await scene.ArrivedAsync(() => scene.Row(a[0]).AttachmentImageBytes is not null).ConfigureAwait(true);
        scene.Push(scene.Next(body: "chữ"));
        await Task.Yield();

        Assert.NotNull(scene.Row(a[0]).AttachmentImageBytes);
        _ = Assert.Single(scene.Workspace.MessageTimeline.SharedMedia.PhotosVideosPreview, static e => e.HasThumbnail);
    }

    [SingleThreadFact]
    public async Task ThePanelOpened_GetsThePicturesThatWereLetGo()
    {
        List<ChatMessageItem> a = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s => a.AddRange([s.Stored(1, s_a)])).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await LetGoAsync(scene, a[0]).ConfigureAwait(true);

        scene.Workspace.Navigation.IsDetailsPaneOpen = true;

        await scene.ArrivedAsync(() => scene.Row(a[0]).AttachmentImageBytes is not null).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task ThePhotosTab_ReadsTheTilesBeyondTheOverview_AndTheClosedPanelHoldsNone()
    {
        List<ChatMessageItem> a = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s =>
            a.AddRange(Enumerable.Range(1, 9).Select(i => s.Stored(i, s_a)))).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.ArrivedAsync(() => a.All(m => scene.Row(m) is { AttachmentImageBytes: null, AttachmentImageWidth: 40 })).ConfigureAwait(true);
        RoomSharedMediaViewModel media = scene.Workspace.MessageTimeline.SharedMedia;

        scene.Workspace.Navigation.IsDetailsPaneOpen = true;
        await scene.ArrivedAsync(() => media.PhotosVideosPreview.Count(static e => e.HasThumbnail) == 8).ConfigureAwait(true);
        Assert.False(media.PhotosVideos[8].HasThumbnail);

        scene.Workspace.Room.DetailsDrawer.OpenPhotosVideosCommand.Execute(null);
        await scene.ArrivedAsync(() => media.PhotosVideos.Count(static e => e.HasThumbnail) == 9).ConfigureAwait(true);

        scene.Workspace.Navigation.IsDetailsPaneOpen = false;
        await scene.ArrivedAsync(() => scene.HeldBytesOf([.. a]) == 0).ConfigureAwait(true);
        Assert.DoesNotContain(media.PhotosVideos, static e => e.HasThumbnail);
    }

    [SingleThreadFact]
    public async Task APictureShownByTwoViews_StaysUntilBothLeft()
    {
        ChatMessageItem message = null!;
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s => message = s.Stored(1, s_a)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await LetGoAsync(scene, message).ConfigureAwait(true);

        scene.Row(message).ShowPictureOnScreen(true);
        scene.Row(message).ShowPictureOnScreen(true);
        await scene.ArrivedAsync(() => scene.Row(message).AttachmentImageBytes is not null).ConfigureAwait(true);
        scene.Row(message).ShowPictureOnScreen(false);
        scene.Push(scene.Next(body: "chữ"));
        Assert.NotNull(scene.Row(message).AttachmentImageBytes);

        scene.Row(message).ShowPictureOnScreen(false);
        scene.Push(scene.Next(body: "nữa"));
        Assert.Null(scene.Row(message).AttachmentImageBytes);
    }

    [SingleThreadFact]
    public async Task RowsBuiltAgainByADrop_KeepTheReadersPlace()
    {
        ChatMessageItem message = null!;
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s => message = s.Stored(1, s_a)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await LetGoAsync(scene, message).ConfigureAwait(true);
        scene.Row(message).ShowPictureOnScreen(true);
        await scene.ArrivedAsync(() => scene.Row(message).AttachmentImageBytes is not null).ConfigureAwait(true);
        int kept = 0;
        scene.Workspace.MessageTimeline.PlaceKeepingRequested += (_, change) =>
        {
            bool held = scene.Row(message).AttachmentImageBytes is not null;
            change();
            kept += held && scene.Row(message).AttachmentImageBytes is null ? 1 : 0;
        };

        scene.Row(message).ShowPictureOnScreen(false);
        scene.Push(scene.Next(body: "chữ"));

        Assert.Null(scene.Row(message).AttachmentImageBytes);
        Assert.Equal(1, kept);
    }

    [SingleThreadFact]
    public async Task ADropWhileAPushedRowWaits_BuildsItFirst_ThenKeepsThePlace()
    {
        QueuedUIDispatcher ui = new();
        ChatMessageItem message = null!;
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s => message = s.Stored(1, s_a), ui).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        bool Ran(Func<bool> condition)
        {
            ui.RunAll();
            return condition();
        }

        await scene.ArrivedAsync(() => Ran(() => scene.Row(message) is { AttachmentImageBytes: null, AttachmentImageWidth: 40 })).ConfigureAwait(true);
        scene.Row(message).ShowPictureOnScreen(true);
        await scene.ArrivedAsync(() => Ran(() => scene.Row(message).AttachmentImageBytes is not null)).ConfigureAwait(true);
        scene.Row(message).ShowPictureOnScreen(false);
        ChatMessageItem pushed = scene.Next(body: "chữ");
        List<bool> pushedRowWasThere = [];
        scene.Workspace.MessageTimeline.PlaceKeepingRequested += (_, change) =>
        {
            pushedRowWasThere.Add(scene.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Any(r => r.MessageId == pushed.MessageId));
            change();
        };

        // The trim is queued before the pass that would show the pushed row.
        scene.Push(pushed);
        scene.Workspace.Navigation.IsDetailsPaneOpen = true;
        scene.Workspace.Navigation.IsDetailsPaneOpen = false;
        ui.RunAll();

        Assert.Null(scene.Row(message).AttachmentImageBytes);
        Assert.NotEmpty(pushedRowWasThere);
        Assert.All(pushedRowWasThere, Assert.True);
    }

    [SingleThreadFact]
    public async Task AWorkspaceClosedBehindTheLock_LeavesTheCacheRefusing()
    {
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(), static _ => { }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        AppShellViewModel shell = FakeWorkspaceShell.Create(new SingleThreadUIDispatcher(), startInWorkspace: false);
        List<bool> emptied = [];
        shell.ForgetDecodedPictures = emptied.Add;
        await shell.AttachSessionAsync(scene.Session).ConfigureAwait(true);
        shell.IsWorkspaceLocked = true;

        await shell.DisposeAsync().ConfigureAwait(true);

        Assert.True(emptied.Count > 1);
        Assert.All(emptied, Assert.True);
    }

    [SingleThreadFact]
    public async Task TheViewersReads_DoNotTouchTheDiskOnTheUIThread()
    {
        List<ChatMessageItem> a = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s =>
            a.AddRange([s.Stored(1, s_a), s.Stored(2, s_a)])).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.ArrivedAsync(() => a.All(m => scene.Row(m) is { AttachmentImageBytes: null, AttachmentImageWidth: 40 })).ConfigureAwait(true);
        List<int> threads = [];
        _ = scene.Session.TryReadCachedObjectBytesAsync(a[0].Attachment!.ObjectId, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            threads.Add(Environment.CurrentManagedThreadId);
            return Task.FromResult<byte[]?>([4, 2]);
        });

        scene.Workspace.MessageTimeline.OpenPhotoViewer(a[1].MessageId);
        PhotoFilmstripItemViewModel neighbour = scene.Workspace.MessageTimeline.PhotoViewer.AllPhotos[0];
        await scene.ArrivedAsync(() => neighbour.HasImageBytes).ConfigureAwait(true);

        Assert.DoesNotContain(Environment.CurrentManagedThreadId, threads);
    }

    [SingleThreadFact]
    public async Task OpenRooms_LoseAfterTheRoomsNobodyHasOpen()
    {
        PictureBudget pictures = new(2000);
        ChatMessageItem first = null!;
        PictureScene one = await PictureScene.OpenLimitedAsync(pictures, s => first = s.Stored(1, s_a)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scopeOne = one.ConfigureAwait(true);
        await one.ArrivedAsync(() => one.Row(first).AttachmentImageBytes is not null).ConfigureAwait(true);
        ChatMessageItem left = null!;
        ChatMessageItem open = null!;
        PictureScene two = await PictureScene.OpenLimitedAsync(pictures, s =>
        {
            left = s.Stored(1, s_a);
            open = s.Stored(1, s_b);
        }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scopeTwo = two.ConfigureAwait(true);
        await two.ArrivedAsync(() => two.Row(left).AttachmentImageBytes is not null).ConfigureAwait(true);

        await two.Workspace.SelectRoomAsync(s_b).ConfigureAwait(true);

        // The room left behind was shown after the other account's open one, and still goes first.
        await two.ArrivedAsync(() => two.Row(open).AttachmentImageBytes is not null && two.HeldBytesOf(left) == 0).ConfigureAwait(true);
        Assert.Equal(1000, one.HeldBytesOf(first));
    }

    [SingleThreadFact]
    public async Task ANeighbourRecalledWhileItIsRead_GetsNoPicture()
    {
        List<ChatMessageItem> a = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s =>
            a.AddRange([s.Stored(1, s_a), s.Stored(2, s_a)])).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.ArrivedAsync(() => a.All(m => scene.Row(m) is { AttachmentImageBytes: null, AttachmentImageWidth: 40 })).ConfigureAwait(true);
        TaskCompletionSource read = new();
        scene.DiskReady = read.Task;
        PhotoViewerViewModel viewer = scene.Workspace.MessageTimeline.PhotoViewer;
        scene.Workspace.MessageTimeline.OpenPhotoViewer(a[1].MessageId);
        PhotoFilmstripItemViewModel neighbour = viewer.AllPhotos[0];

        scene.Push(scene.Recalled(a[0]));
        read.SetResult();
        await scene.ArrivedAsync(() => viewer.SelectedPhoto is { HasImageBytes: true }).ConfigureAwait(true);

        Assert.False(neighbour.HasImageBytes);
    }

    [SingleThreadFact]
    public async Task LockingAndSigningOut_EmptyTheDecodedPictures()
    {
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(), static _ => { }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        AppShellViewModel shell = FakeWorkspaceShell.Create(new SingleThreadUIDispatcher(), startInWorkspace: false);
        await using ConfiguredAsyncDisposable shellScope = shell.ConfigureAwait(true);
        List<bool> emptied = [];
        shell.ForgetDecodedPictures = emptied.Add;
        await shell.AttachSessionAsync(scene.Session).ConfigureAwait(true);
        Assert.Empty(emptied);

        shell.IsWorkspaceLocked = true;
        Assert.Equal([true], emptied);
        shell.IsWorkspaceLocked = false;
        Assert.Equal([true, false], emptied);

        await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
        await scene.ArrivedAsync(() => emptied.Count == 3).ConfigureAwait(true);
        Assert.False(emptied[^1]);
    }

    [SingleThreadFact]
    public async Task TwoAccounts_ShareOneLimit()
    {
        PictureBudget pictures = new(1000);
        ChatMessageItem first = null!;
        PictureScene one = await PictureScene.OpenLimitedAsync(pictures, s => first = s.Stored(1, s_a)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scopeOne = one.ConfigureAwait(true);
        await one.ArrivedAsync(() => one.Row(first).AttachmentImageBytes is not null).ConfigureAwait(true);

        ChatMessageItem second = null!;
        PictureScene two = await PictureScene.OpenLimitedAsync(pictures, s => second = s.Stored(1, s_a)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scopeTwo = two.ConfigureAwait(true);

        await one.ArrivedAsync(() => one.DiskReadsOf(first) == 1 && one.HeldBytesOf(first) == 0).ConfigureAwait(true);
        Assert.Equal(1000, two.HeldBytesOf(second));
    }

    [SingleThreadFact]
    public async Task ForwardSaveCopyAndTheViewer_WorkForAPictureWhoseBytesAreGone()
    {
        ChatMessageItem message = null!;
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s => message = s.Stored(1, s_a)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await LetGoAsync(scene, message).ConfigureAwait(true);
        byte[] stored = scene.Cached[message.Attachment!.ObjectId];
        scene.Download = _ => Task.FromResult<byte[]?>(stored);

        await ((IAsyncRelayCommand)scene.Row(message).DownloadAttachmentCommand!).ExecuteAsync(null).ConfigureAwait(true);
        scene.Row(message).ShareCommand!.Execute(null);
        MessageTimelineViewModel timeline = scene.Workspace.MessageTimeline;
        Assert.True(timeline.ShareDialog.IsOpen);
        timeline.OpenPhotoViewer(message.MessageId);
        PhotoViewerViewModel viewer = timeline.PhotoViewer;
        await scene.ArrivedAsync(() => viewer.SelectedPhoto is { HasImageBytes: true }).ConfigureAwait(true);
        await viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);
        await viewer.SaveImageCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(stored, Assert.Single(scene.Copied));
        Assert.Equal(2, scene.Picker.SavedFiles.Count);
    }

    [SingleThreadFact]
    public async Task TheViewer_ReadsItsNeighboursFromTheDeviceOnly_AndKeepsNothingWhenClosed()
    {
        List<ChatMessageItem> a = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(0), s =>
            a.AddRange([s.Stored(1, s_a), s.Stored(2, s_a), s.Stored(3, s_a), s.Stored(4, s_a)])).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.ArrivedAsync(() => a.All(m => scene.DiskReadsOf(m) == 1) && scene.HeldBytesOf([.. a]) == 0).ConfigureAwait(true);
        PhotoViewerViewModel viewer = scene.Workspace.MessageTimeline.PhotoViewer;

        // The later neighbour is no longer on the device: nothing fetches it until it is the one shown.
        _ = scene.Cached.Remove(a[2].Attachment!.ObjectId);
        scene.Workspace.MessageTimeline.OpenPhotoViewer(a[1].MessageId);
        await scene.ArrivedAsync(() => viewer.AllPhotos.Count(static p => p.HasImageBytes) == 2).ConfigureAwait(true);

        Assert.False(viewer.AllPhotos[2].HasImageBytes);
        Assert.False(viewer.AllPhotos[3].HasImageBytes);
        Assert.Equal(2000, scene.HeldBytesOf([.. a]));
        Assert.Equal(0, scene.Downloads);

        viewer.CloseCommand.Execute(null);

        Assert.Empty(viewer.AllPhotos);
        Assert.Empty(viewer.DateGroups);
        Assert.Null(viewer.SelectedPhoto);
        Assert.Equal(0, scene.HeldBytesOf([.. a]));
    }

    [SingleThreadFact]
    public async Task TheAppLeavingTheFront_DropsEveryPictureOffScreen()
    {
        List<ChatMessageItem> a = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(), s =>
            a.AddRange([s.Stored(1, s_a), s.Stored(2, s_a)])).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        AppShellViewModel shell = FakeWorkspaceShell.Create(new SingleThreadUIDispatcher(), startInWorkspace: false);
        await using ConfiguredAsyncDisposable shellScope = shell.ConfigureAwait(true);
        await shell.AttachSessionAsync(scene.Session).ConfigureAwait(true);
        shell.ActiveWorkspace!.Navigation.IsDetailsPaneOpen = false;
        MessageEntryViewModel[] Rows() => [.. shell.ActiveWorkspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
        await scene.ArrivedAsync(() => Rows().Count(static r => r.AttachmentImageBytes is not null) == 2).ConfigureAwait(true);
        Rows()[0].ShowPictureOnScreen(true);

        shell.SetAppInFront(false);

        Assert.NotNull(Rows()[0].AttachmentImageBytes);
        Assert.Null(Rows()[1].AttachmentImageBytes);
    }

    [SingleThreadFact]
    public async Task AStartInTheTray_KeepsNoPictureBytes_UntilTheWindowIsShown()
    {
        List<ChatMessageItem> a = [];
        PictureScene scene = await PictureScene.OpenLimitedAsync(new PictureBudget(), s => a.AddRange([s.Stored(1, s_a)])).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        AppShellViewModel shell = FakeWorkspaceShell.Create(new SingleThreadUIDispatcher(), startInWorkspace: false);
        await using ConfiguredAsyncDisposable shellScope = shell.ConfigureAwait(true);
        shell.SetAppInFront(false);

        await shell.AttachSessionAsync(scene.Session).ConfigureAwait(true);
        MessageTimelineViewModel timeline = shell.ActiveWorkspace!.MessageTimeline;
        MessageEntryViewModel Row() => timeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
        await scene.ArrivedAsync(() => timeline.TimelineEntries.OfType<MessageEntryViewModel>().Any()
            && Row() is { AttachmentImageBytes: null, AttachmentImageWidth: 40 }).ConfigureAwait(true);
        Assert.True(shell.ActiveWorkspace.Navigation.IsDetailsPaneOpen);
        Assert.DoesNotContain(timeline.SharedMedia.PhotosVideosPreview, static e => e.HasThumbnail);

        shell.SetAppInFront(true);

        await scene.ArrivedAsync(() => Row().AttachmentImageBytes is not null).ConfigureAwait(true);
        _ = Assert.Single(timeline.SharedMedia.PhotosVideosPreview, static e => e.HasThumbnail);
    }

    [SingleThreadFact]
    public async Task APictureOnItsWayToTheRows_IsNotReadAgain()
    {
        ConcurrentQueue<Action> posted = new();
        IUIDispatcher dispatcher = Substitute.For<IUIDispatcher>();
        dispatcher.When(d => d.Post(Arg.Any<Action>())).Do(call => posted.Enqueue(call.Arg<Action>()));
        IObjectStorageWorkspaceSession storage = Substitute.For<IObjectStorageWorkspaceSession>();
        _ = storage.IsObjectCachedLocally(Arg.Any<Guid>()).Returns(true);
        _ = storage.TryReadCachedObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>([1]));
        MessageMediaHydrator hydrator = new(storage, dispatcher);
        List<ChatMessageItem> messages = [PictureScene.Message(1, PictureScene.Picture() with { ImageBytes = null })];
        int rows = 0;
        void Hydrate() => hydrator.Hydrate(s_a, messages, false, (_, _, _, _) => rows++);

        Hydrate();
        await PictureScene.UntilAsync(() => !posted.IsEmpty).ConfigureAwait(true);
        // Time for the load to end; the rows do not have the picture yet.
        await Task.Delay(200).ConfigureAwait(true);
        Hydrate();
        await Task.Delay(200).ConfigureAwait(true);

        _ = Assert.Single(posted);
        _ = posted.TryDequeue(out Action? give);
        give!();
        Hydrate();
        await PictureScene.UntilAsync(() => !posted.IsEmpty).ConfigureAwait(true);
        Assert.Equal(1, rows);
    }

    // Read and let go: only letting go gives a row the size of its picture.
    private static Task LetGoAsync(PictureScene scene, ChatMessageItem message)
        => PictureScene.UntilAsync(() => scene.Row(message) is { AttachmentImageBytes: null, AttachmentImageWidth: 40 });

    private static async Task ShowAsync(PictureScene scene, Guid roomId, List<ChatMessageItem> pictures)
    {
        await scene.Workspace.SelectRoomAsync(roomId).ConfigureAwait(true);
        await scene.ArrivedAsync(() => pictures.All(m => Bytes(scene, m) is not null)).ConfigureAwait(true);
    }

    // Read in a method of its own, so that no local of a test keeps an array alive.
    private static byte[]? Bytes(PictureScene scene, ChatMessageItem message)
        => scene.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()
            .SingleOrDefault(r => r.MessageId == message.MessageId)?.AttachmentImageBytes;
}
