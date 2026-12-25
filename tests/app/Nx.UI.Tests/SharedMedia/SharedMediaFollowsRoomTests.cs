// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using System.Threading.Tasks;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>The shared media panel of the open room follows what the session brings, and refuses what was recalled.</summary>
public sealed class SharedMediaFollowsRoomTests
{
    [SingleThreadFact]
    public async Task PushedFilePictureAndLink_AreListed_AnEditRemovesTheLink_ARecallTheFile()
    {
        PictureScene scene = await PictureScene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            RoomSharedMediaViewModel panel = scene.Workspace.MessageTimeline.SharedMedia;
            ChatMessageItem file = scene.Next(PictureScene.File("a.pdf"));
            ChatMessageItem picture = scene.Next(PictureScene.Picture()) with { IsMine = true };
            ChatMessageItem text = scene.Next(body: "chưa có liên kết");
            scene.Push(file);
            scene.Push(picture);
            scene.Push(text);

            Assert.Equal(["a.pdf"], panel.Files.Select(static e => e.FileName));
            Assert.Equal([picture.MessageId], panel.PhotosVideos.Select(static e => e.MessageId));
            Assert.Empty(panel.Links);

            ChatMessageItem linked = text with { Body = "xem https://example.test/a", ModSeq = 10 };
            scene.Push(linked);
            Assert.Equal(["https://example.test/a"], panel.Links.Select(static e => e.FileName));

            scene.Push(linked with { Body = "xem https://example.test/b", ModSeq = 11 });
            Assert.Equal(["https://example.test/b"], panel.Links.Select(static e => e.FileName));

            scene.Push(linked with { Body = "đã bỏ", ModSeq = 12 });
            Assert.Empty(panel.Links);

            scene.Push(scene.Recalled(file));
            Assert.Empty(panel.Files);
            _ = Assert.Single(panel.PhotosVideos);
        }
    }

    [SingleThreadFact]
    public async Task PlainText_RebuildsNothing_AndARebuildKeepsSelectionAndFilter()
    {
        ChatMessageItem file = PictureScene.Message(1, PictureScene.File("a.pdf"));
        PictureScene scene = await PictureScene.OpenAsync(page: file).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            RoomSharedMediaViewModel panel = scene.Workspace.MessageTimeline.SharedMedia;
            SharedMediaEntryViewModel entry = Assert.Single(panel.Files);
            entry.ToggleSelectionCommand.Execute(null);
            panel.FilesTab.Query = "a";

            ChatMessageItem text = scene.Next(body: "chào");
            scene.Push(text);
            scene.Push(text with { Body = "chào cả nhà", ModSeq = 9 });
            scene.Push(scene.Recalled(text));

            Assert.Same(entry, Assert.Single(panel.Files));

            scene.Push(scene.Next(PictureScene.File("b.pdf")));

            Assert.Equal(2, panel.Files.Count);
            Assert.True(panel.Files.Single(static e => e.FileName == "a.pdf").IsSelected);
            Assert.Equal("a", panel.FilesTab.Query);
            Assert.Equal(1, panel.SelectedCount);
        }
    }

    [SingleThreadFact]
    public async Task RecallBroughtByTheCatchUpAfterAReconnect_LeavesThePanel()
    {
        ChatMessageItem file = PictureScene.Message(1, PictureScene.File("a.pdf"));
        PictureScene scene = await PictureScene.OpenAsync(page: file).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            RoomSharedMediaViewModel panel = scene.Workspace.MessageTimeline.SharedMedia;
            _ = Assert.Single(panel.Files);

            scene.Page[0] = scene.Recalled(file);
            scene.Reconnect();

            await PictureScene.UntilAsync(() => panel.Files.Count == 0).ConfigureAwait(true);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecallDuringARunningDownload_WritesNothing(bool bulk)
    {
        ChatMessageItem file = PictureScene.Message(1, PictureScene.File("a.pdf"));
        PictureScene scene = await PictureScene.OpenAsync(page: file).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource<byte[]?> download = new();
            scene.Download = () => download.Task;
            RoomSharedMediaViewModel panel = scene.Workspace.MessageTimeline.SharedMedia;
            SharedMediaEntryViewModel entry = Assert.Single(panel.Files);
            Task running;
            if (bulk)
            {
                entry.ToggleSelectionCommand.Execute(null);
                running = panel.BulkDownloadCommand.ExecuteAsync(null);
            }
            else
            {
                running = entry.DownloadCommand.ExecuteAsync(null);
            }

            scene.Push(scene.Recalled(file));
            download.SetResult([1, 2]);
            await running.ConfigureAwait(true);

            Assert.Equal(1, scene.Downloads);
            Assert.Empty(scene.Picker.SavedFiles);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecallOfARowTheTimelineNoLongerHolds_StillStopsTheDownload(bool pushed)
    {
        ChatMessageItem file = PictureScene.Message(5, PictureScene.File("a.pdf"));
        PictureScene scene = await PictureScene.OpenAsync(page: file).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource<byte[]?> download = new();
            scene.Download = () => download.Task;
            Task running = Assert.Single(scene.Workspace.MessageTimeline.SharedMedia.Files).DownloadCommand.ExecuteAsync(null);

            // The page after the reconnect no longer reaches back to the file.
            ChatMessageItem newest = PictureScene.Message(200, body: "mới");
            scene.Page.Clear();
            scene.Page.Add(newest);
            scene.Changes = pushed ? [] : [scene.Recalled(file)];
            scene.Reconnect();
            await PictureScene.UntilAsync(() => scene.Workspace.MessageTimeline.SharedMedia.Files.Count == 0).ConfigureAwait(true);
            if (pushed)
            {
                scene.Push(scene.Recalled(file));
            }

            download.SetResult([1, 2]);
            await running.ConfigureAwait(true);

            Assert.Empty(scene.Picker.SavedFiles);
        }
    }

    [SingleThreadFact]
    public async Task RecallOfOneOfTwoMessagesWithTheSameFile_LeavesTheOtherSavable()
    {
        ChatAttachmentPreview shared = PictureScene.File("a.pdf");
        ChatMessageItem first = PictureScene.Message(1, shared);
        ChatMessageItem second = PictureScene.Message(2, shared);
        PictureScene scene = await PictureScene.OpenAsync(page: [first, second]).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Push(scene.Recalled(first));

            await Assert.Single(scene.Workspace.MessageTimeline.SharedMedia.Files).DownloadCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(["a.pdf"], scene.Picker.SavedFiles);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyOfAPicture_WritesTheClipboardOnlyWhileItIsNotRecalled(bool recall)
    {
        ChatMessageItem picture = PictureScene.Message(1, PictureScene.Picture());
        PictureScene scene = await PictureScene.OpenAsync(autoPreload: false, picture).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource<byte[]?> download = new();
            scene.Download = () => download.Task;
            Task running = Assert.Single(scene.Workspace.MessageTimeline.SharedMedia.PhotosVideos).CopyCommand.ExecuteAsync(null);
            if (recall)
            {
                scene.Push(scene.Recalled(picture));
            }

            download.SetResult([1, 2]);
            await running.ConfigureAwait(true);

            Assert.Equal(recall ? 0 : 1, scene.Copied.Count);
        }
    }

    [SingleThreadFact]
    public async Task ViewerSaveOfARecalledPictureTheTimelineNoLongerHolds_WritesNothing()
    {
        ChatMessageItem picture = PictureScene.Message(5, PictureScene.Picture());
        PictureScene scene = await PictureScene.OpenAsync(autoPreload: false, picture).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource<byte[]?> download = new();
            scene.Download = () => download.Task;
            scene.Workspace.MessageTimeline.OpenPhotoViewer(picture.MessageId);
            Task running = scene.Workspace.MessageTimeline.PhotoViewer.SaveImageCommand.ExecuteAsync(null);

            ChatMessageItem newest = PictureScene.Message(200, body: "mới");
            scene.Page.Clear();
            scene.Page.Add(newest);
            scene.Changes = [scene.Recalled(picture)];
            scene.Reconnect();
            await PictureScene.UntilAsync(() => scene.Workspace.MessageTimeline.SharedMedia.PhotosVideos.Count == 0).ConfigureAwait(true);

            download.SetResult([1, 2]);
            await running.ConfigureAwait(true);

            Assert.Empty(scene.Picker.SavedFiles);
        }
    }
}
