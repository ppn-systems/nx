// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

/// <summary>What a phone does with a received attachment: a copy for another app, a save to the device, no folder.</summary>
public sealed partial class AttachmentSaveTruthTests
{
    [Fact]
    public async Task Phone_Open_HandsTheBytesToAnotherApp_AndSavesNoFile()
    {
        IVideoPlaybackService viewer = Viewer(opens: true);
        Harness h = await Harness.CreateAsync(phone: viewer).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.RunAsync(FileAction.Open).ConfigureAwait(true);

            _ = viewer.Received(1).OpenAsync(Harness.FileObject, "report.pdf", Arg.Is<byte[]>(b => b.SequenceEqual(s_real)), Arg.Any<CancellationToken>());
            _ = h.Picker.DidNotReceiveWithAnyArgs().SaveToDownloadsAsync(default!, default!, default);
            _ = h.Picker.DidNotReceiveWithAnyArgs().OpenInDefaultAppAsync(default!, default);
            h.AssertNothingRemembered();
            Assert.False(h.Vm.ActionBanner.HasText);
        }
    }

    [Fact]
    public async Task Phone_Open_WithNoAppForTheType_SaysItCouldNotBeOpened()
    {
        Harness h = await Harness.CreateAsync(phone: Viewer(opens: false)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.RunAsync(FileAction.Open).ConfigureAwait(true);

            Assert.Equal(h.Loc.AttachmentOpenFailedNotice, h.Vm.ActionBanner.Text);
        }
    }

    [Fact]
    public async Task Phone_Open_OfAPackage_DownloadsAndOpensNothing_AndSaysWhy()
    {
        IVideoPlaybackService viewer = Viewer(opens: true);
        Harness h = await Harness.CreateAsync(phone: viewer, fileName: "tool.apk").ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Session.ClearReceivedCalls();
            h.Session.Objects.ClearReceivedCalls();

            await h.RunAsync(FileAction.Open).ConfigureAwait(true);

            Assert.Equal(h.Loc.AttachmentNeverOpenedNotice, h.Vm.ActionBanner.Text);
            _ = h.Session.Objects.DidNotReceiveWithAnyArgs().DownloadObjectBytesAsync(default, default);
            _ = viewer.DidNotReceiveWithAnyArgs().OpenAsync(default, default!, default!, default);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Phone_Open_InARoomThatBlocksSharing_HandsNothingOver(bool blockedDuringTheDownload)
    {
        IVideoPlaybackService viewer = Viewer(opens: true);
        Harness h = await Harness.CreateAsync(phone: viewer).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            if (blockedDuringTheDownload)
            {
                h.BlockSharingDuringDownload(Harness.RoomA);
            }
            else
            {
                h.BlockSharing(Harness.RoomA);
            }

            await h.RunAsync(FileAction.Open).ConfigureAwait(true);

            _ = viewer.DidNotReceiveWithAnyArgs().OpenAsync(default, default!, default!, default);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Phone_VideoCard_OpensOnlyWhileTheRoomAllowsSharing(bool blockedBefore, bool blockedDuringTheDownload)
    {
        IVideoPlaybackService viewer = Viewer(opens: true);
        Harness h = await Harness.CreateAsync(phone: viewer, fileName: "clip.mp4", contentType: "video/mp4").ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            if (blockedBefore)
            {
                h.BlockSharing(Harness.RoomA);
            }

            if (blockedDuringTheDownload)
            {
                h.BlockSharingDuringDownload(Harness.RoomA);
            }

            MessageEntryViewModel row = h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First();
            Assert.True(row.IsVideoAttachment);
            await row.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = viewer.Received(blockedBefore || blockedDuringTheDownload ? 0 : 1)
                .OpenAsync(Harness.FileObject, "clip.mp4", Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task Phone_HasNoShowInFolder_AndSaveToDeviceRevealsNothing()
    {
        Harness h = await Harness.CreateAsync(phone: Viewer(opens: true)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel row = h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First();
            Assert.False(row.HasOpenAttachmentFolderAction);
            Assert.True(row.HasDownloadAttachmentAction);

            await h.RunAsync(FileAction.SharedMediaSaveToDevice).ConfigureAwait(true);

            _ = h.Picker.Received(1).SaveFileWithPathAsync("report.pdf", Arg.Is<byte[]>(b => b.SequenceEqual(s_real)), Arg.Any<CancellationToken>());
            _ = h.Picker.DidNotReceiveWithAnyArgs().RevealInFileManagerAsync(default!, default);
            h.AssertNothingRemembered();
        }
    }

    [Theory]
    [InlineData(FileAction.Save)]
    [InlineData(FileAction.SharedMediaDownload)]
    [InlineData(FileAction.SharedMediaSaveToDevice)]
    public async Task Phone_ASaveThatWorked_IsSaid(FileAction action)
    {
        Harness h = await Harness.CreateAsync(phone: Viewer(opens: true)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.RunAsync(action).ConfigureAwait(true);

            Assert.Equal(h.Loc.AttachmentSavedNotice, h.Vm.ActionBanner.Text);
        }
    }

    [Fact]
    public async Task Desktop_ASaveThatWorked_SaysNothing()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.RunAsync(FileAction.SharedMediaDownload).ConfigureAwait(true);

            Assert.False(h.Vm.ActionBanner.HasText);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Phone_PhotoViewerSave_SaysSavedOnlyWhenItWas(bool saved)
    {
        Harness h = await Harness.CreateAsync(phone: Viewer(opens: true)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Picker.SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(saved);
            h.Vm.MessageTimeline.OpenPhotoViewer(h.PhotoMessageId);
            PhotoViewerViewModel viewer = h.Vm.MessageTimeline.PhotoViewer;

            await viewer.SaveImageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(saved ? h.Loc.AttachmentSavedNotice : string.Empty, viewer.Notice.Text);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Phone_BulkDownload_SaysHowManyWereSaved_OrNothingWhenCancelled(bool saved)
    {
        Harness h = await Harness.CreateAsync(phone: Viewer(opens: true)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Picker.SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(saved);
            RoomSharedMediaViewModel media = SelectAllFiles(h);

            await media.BulkDownloadCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(saved ? h.Loc.Format("AttachmentBulkSavedFormat", 3) : string.Empty, h.Vm.ActionBanner.Text);
        }
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 0)]
    public async Task BulkDownload_AfterAnotherRoomIsShown_FollowsTheRoomItStartedIn(bool startRoomIsBlocked, int written)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            RoomSharedMediaViewModel media = SelectAllFiles(h);
            bool switched = false;
            _ = h.Session.Objects.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(async Task<byte[]?> (_) =>
            {
                // The first item is on its way when the member opens the other room; only one of the two blocks sharing.
                if (!switched)
                {
                    switched = true;
                    h.BlockSharing(startRoomIsBlocked ? Harness.RoomA : Harness.RoomB);
                    await h.Vm.SelectRoomAsync(Harness.RoomB).ConfigureAwait(true);
                }

                return s_real;
            });

            await media.BulkDownloadCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.Picker.Received(written).SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
        }
    }

    private static RoomSharedMediaViewModel SelectAllFiles(Harness h)
    {
        RoomSharedMediaViewModel media = h.Vm.MessageTimeline.SharedMedia;
        media.Rebuild(s_room);
        media.EnterSelectionCommand.Execute(null);
        foreach (SharedMediaEntryViewModel entry in media.Files)
        {
            entry.ToggleSelectionCommand.Execute(null);
        }

        return media;
    }

    [Fact]
    public async Task Desktop_KeepsShowInFolder()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First().HasOpenAttachmentFolderAction);
        }
    }

    [Theory]
    [InlineData(FileAction.Save)]
    [InlineData(FileAction.SharedMediaSaveToDevice)]
    public async Task Phone_CancelledSave_ShowsNoNotice(FileAction action)
    {
        Harness h = await Harness.CreateAsync(phone: Viewer(opens: true)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Picker.SaveFileWithPathAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns((string?)null);

            await h.RunAsync(action).ConfigureAwait(true);

            Assert.False(h.Vm.ActionBanner.HasText);
            h.AssertNothingRemembered();
        }
    }

    private static IVideoPlaybackService Viewer(bool opens)
    {
        IVideoPlaybackService viewer = Substitute.For<IVideoPlaybackService>();
        _ = viewer.OpenAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(opens);
        return viewer;
    }
}
