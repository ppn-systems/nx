// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Specialized;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>A picture that finishes loading changes its own tile in the shared media panel, not the lists.</summary>
public sealed class PictureTileTests
{
    [SingleThreadFact]
    public async Task APictureThatFinishesLoading_FillsItsTile_WithoutBuildingTheListsAgain()
    {
        PictureScene scene = await PictureScene.OpenAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            RoomSharedMediaViewModel panel = scene.Workspace.MessageTimeline.SharedMedia;
            TaskCompletionSource<byte[]?> download = new();
            scene.Download = _ => download.Task;
            scene.Push(scene.Next(body: "xem https://example.test/a"));
            ChatMessageItem picture = scene.Next(PictureScene.Picture());
            scene.Push(picture);
            SharedMediaEntryViewModel tile = Assert.Single(panel.PhotosVideos);
            SharedMediaEntryViewModel link = Assert.Single(panel.Links);
            Assert.False(tile.HasThumbnail);

            int rebuilt = 0;
            panel.PhotosVideos.CollectionChanged += count;
            panel.PhotosVideosPreview.CollectionChanged += count;
            panel.Links.CollectionChanged += count;
            panel.LinksPreview.CollectionChanged += count;

            download.SetResult([4, 2]);
            await PictureScene.UntilAsync(() => tile.HasThumbnail).ConfigureAwait(true);

            Assert.Equal(0, rebuilt);
            Assert.Same(tile, Assert.Single(panel.PhotosVideosPreview));
            Assert.Same(link, Assert.Single(panel.Links));
            Assert.Equal([4, 2], tile.ThumbnailBytes!);

            // An edit brings the message without its bytes: it keeps those read, and nothing is read again.
            scene.Push(picture with { Body = "chú thích", ModSeq = 9 });
            Assert.True(tile.HasThumbnail);
            Assert.Equal([4, 2], tile.ThumbnailBytes!);
            Assert.Equal(1, scene.DownloadsOf(picture));

            // A new file of the room still builds them.
            scene.Push(scene.Next(PictureScene.Picture("hai.png")));
            Assert.Equal(2, panel.PhotosVideos.Count);
            Assert.True(rebuilt > 0);

            void count(object? sender, NotifyCollectionChangedEventArgs e) => rebuilt++;
        }
    }
}
