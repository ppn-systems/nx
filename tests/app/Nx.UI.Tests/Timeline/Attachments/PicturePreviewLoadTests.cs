// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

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
            scene.Download = _ => download.Task;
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
            scene.Download = static _ => Task.FromResult<byte[]?>(null);

            await scene.Row(picture).PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(scene.Row(picture).ShowAttachmentLoadButton);
            Assert.Equal(scene.Loc.AttachmentUnavailableNotice, scene.Workspace.ActionBanner.Text);

            scene.Download = static _ => Task.FromResult<byte[]?>([4, 2]);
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
            bool works = false;
            scene.Download = id =>
            {
                if (id == picture.Attachment!.ObjectId && !works)
                {
                    return Task.FromResult<byte[]?>(null);
                }

                // What the session does with a download that worked: the object is on the device.
                scene.Cached[id] = [4, 2];
                return Task.FromResult<byte[]?>([4, 2]);
            };
            scene.Page.Add(picture);
            scene.Push(picture);
            await scene.ArrivedAsync(() => scene.DownloadsOf(picture) == 1).ConfigureAwait(true);

            // Another picture arrives: its download shows that the rows were drawn and asked for again.
            await ArriveAsync().ConfigureAwait(true);
            Assert.Equal(1, scene.DownloadsOf(picture));

            // Still failing: the reconnect tries once, and no later rebuild tries again.
            scene.Reconnect();
            await scene.ArrivedAsync(() => scene.DownloadsOf(picture) == 2).ConfigureAwait(true);
            await ArriveAsync().ConfigureAwait(true);
            Assert.Equal(2, scene.DownloadsOf(picture));

            works = true;
            scene.Reconnect();

            await scene.ArrivedAsync(() => scene.Row(picture).ShowRenderedImagePreview).ConfigureAwait(true);
            Assert.Equal(3, scene.DownloadsOf(picture));
        }

        async Task ArriveAsync()
        {
            ChatMessageItem other = scene.Next(PictureScene.Picture());
            scene.Page.Add(other);
            scene.Push(other);
            await scene.ArrivedAsync(() => scene.Row(other).ShowRenderedImagePreview).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task FailedPicture_IsTriedAgainAfterAReconnect_AlsoWhenTheResyncFails()
    {
        ChatMessageItem picture = PictureScene.Message(1, PictureScene.Picture());
        PictureScene scene = await PictureScene.OpenAsync(page: []).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Download = static _ => Task.FromResult<byte[]?>(null);
            scene.Push(picture);
            await scene.ArrivedAsync(() => scene.DownloadsOf(picture) == 1).ConfigureAwait(true);
            ChatMessageItem other = scene.Next(PictureScene.Picture());
            scene.Download = id => Task.FromResult<byte[]?>(id == other.Attachment!.ObjectId ? [4, 2] : null);
            scene.Push(other);
            await scene.ArrivedAsync(() => scene.Row(other).ShowRenderedImagePreview).ConfigureAwait(true);

            scene.Download = static _ => Task.FromResult<byte[]?>([4, 2]);
            _ = scene.Session.LoadRoomsAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromException<IReadOnlyList<ConversationRoomItem>>(new TimeoutException()));
            scene.Reconnect();

            await scene.ArrivedAsync(() => scene.Row(picture).ShowRenderedImagePreview).ConfigureAwait(true);
        }
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PictureRecalledWhileItLoads_IsNotShown_AndNothingIsSaid(bool fails)
    {
        ChatMessageItem picture = PictureScene.Message(1, PictureScene.Picture());
        PictureScene scene = await PictureScene.OpenAsync(autoPreload: false, picture).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            TaskCompletionSource<byte[]?> download = new();
            scene.Download = _ => download.Task;
            Task loading = scene.Row(picture).PrimaryAttachmentCardActionCommand.ExecuteAsync(null);

            scene.Push(scene.Recalled(picture));
            download.SetResult(fails ? null : [4, 2]);
            await loading.ConfigureAwait(true);

            Assert.False(scene.Row(picture).ShowRenderedImagePreview);
            Assert.Equal(string.Empty, scene.Workspace.ActionBanner.Text);
        }
    }
}
