// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>A click loads a picture whatever the preference says, and a failed picture is tried again after a reconnect.</summary>
public sealed class PicturePreviewLoadTests
{
    [SingleThreadFact]
    public async Task ClickWithPreviewsOff_DownloadsOnce_AndShowsThePicture()
    {
        ChatMessageItem picture = PictureScene.Message(1, PictureScene.Picture());
        PictureScene scene = await PictureScene.OpenAsync(autoPreload: false, picture).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource<byte[]?> download = new();
            scene.Download = () => download.Task;
            Assert.True(scene.Row(picture).ShowAttachmentLoadButton);
            Assert.Equal(0, scene.Downloads);

            Task first = scene.Row(picture).PrimaryAttachmentCardActionCommand.ExecuteAsync(null);
            Task second = scene.Row(picture).PrimaryAttachmentCardActionCommand.ExecuteAsync(null);
            download.SetResult([4, 2]);
            await Task.WhenAll(first, second).ConfigureAwait(true);

            Assert.Equal(1, scene.Downloads);
            Assert.True(scene.Row(picture).ShowRenderedImagePreview);
            Assert.False(scene.Row(picture).ShowAttachmentLoadButton);
            Assert.False(scene.Workspace.MessageTimeline.PhotoViewer.IsOpen);
            Assert.True(Assert.Single(scene.Workspace.MessageTimeline.SharedMedia.PhotosVideos).HasThumbnail);
        }
    }

    [SingleThreadFact]
    public async Task ClickThatFails_SaysWhy_KeepsAskingToLoad_AndCanBeRetried()
    {
        ChatMessageItem picture = PictureScene.Message(1, PictureScene.Picture());
        PictureScene scene = await PictureScene.OpenAsync(autoPreload: false, picture).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Download = static () => Task.FromResult<byte[]?>(null);

            await scene.Row(picture).PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(scene.Row(picture).ShowAttachmentLoadButton);
            Assert.Equal(scene.Loc.AttachmentUnavailableNotice, scene.Workspace.ActionBanner.Text);

            scene.Download = static () => Task.FromResult<byte[]?>([4, 2]);
            await scene.Row(picture).PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(2, scene.Downloads);
            Assert.True(scene.Row(picture).ShowRenderedImagePreview);
            Assert.Equal(string.Empty, scene.Workspace.ActionBanner.Text);
        }
    }

    [SingleThreadFact]
    public async Task ClickOnAPictureOnTheDevice_DownloadsNothing()
    {
        ChatMessageItem picture = PictureScene.Message(1, PictureScene.Picture());
        PictureScene scene = await PictureScene.OpenAsync(autoPreload: false, picture).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            // Saved to the device after the row was built: nothing has read it yet.
            scene.Cached[picture.Attachment!.ObjectId] = [4, 2];

            await scene.Row(picture).PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(0, scene.Downloads);
            Assert.True(scene.Row(picture).ShowRenderedImagePreview);
        }
    }

    [SingleThreadFact]
    public async Task FailedPicture_IsNotRepeatedByARebuild_AndIsTriedAgainOnceAfterAReconnect()
    {
        ChatMessageItem picture = PictureScene.Message(1, PictureScene.Picture());
        PictureScene scene = await PictureScene.OpenAsync(page: []).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Download = static () => Task.FromResult<byte[]?>(null);
            scene.Push(picture);
            scene.Page.Add(picture);
            await PictureScene.UntilAsync(() => scene.Downloads == 1).ConfigureAwait(true);
            await Task.Delay(100).ConfigureAwait(true);
            scene.Push(scene.Next(body: "vẽ lại"));
            await Task.Delay(100).ConfigureAwait(true);
            Assert.Equal(1, scene.Downloads);

            // Still failing: the reconnect tries once, and neither the resync nor a later rebuild tries again.
            scene.Reconnect();
            await PictureScene.UntilAsync(() => scene.Downloads == 2).ConfigureAwait(true);
            await Task.Delay(100).ConfigureAwait(true);
            scene.Push(scene.Next(body: "vẽ lại lần nữa"));
            await Task.Delay(100).ConfigureAwait(true);
            Assert.Equal(2, scene.Downloads);

            // What the session does with a download that worked: the object is on the device.
            scene.Download = () =>
            {
                scene.Cached[picture.Attachment!.ObjectId] = [4, 2];
                return Task.FromResult<byte[]?>([4, 2]);
            };
            scene.Reconnect();

            await PictureScene.UntilAsync(() => scene.Row(picture).ShowRenderedImagePreview).ConfigureAwait(true);
            Assert.Equal(3, scene.Downloads);
        }
    }
}
