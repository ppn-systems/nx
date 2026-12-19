// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NSubstitute;
using Nx.Shell.Platform;
using Nx.Shell.Services;
using Nx.UI.Components.Controls;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Timeline;
using Xunit;

namespace Nx.UI.Tests;

/// <summary>Video attachment model, playback service, picker size cap and card rendering.</summary>
[Collection("Headless")]
public sealed class VideoAttachmentTests
{
    [Fact]
    public void Create_VideoContentType_SetsIsVideoAndNotImage()
    {
        ChatAttachmentPreview preview = ChatAttachmentPreview.Create(Guid.NewGuid(), "clip.mp4", "video/mp4", 1024);
        Assert.True(preview.IsVideo);
        Assert.False(preview.IsImage);
    }

    [Fact]
    public void Create_VideoByExtensionWhenOctetStream_SetsIsVideo()
    {
        ChatAttachmentPreview preview = ChatAttachmentPreview.Create(Guid.NewGuid(), "clip.MOV", "application/octet-stream", 1024);
        Assert.True(preview.IsVideo);
        Assert.False(ChatAttachmentPreview.Create(Guid.NewGuid(), "notes.pdf", "application/pdf", 10).IsVideo);
    }

    [Fact]
    public async Task PrimaryAction_OnVideo_DownloadsThenOpensWithPlaybackService()
    {
        Guid objectId = Guid.NewGuid();
        byte[] bytes = [1, 2, 3];
        IVideoPlaybackService playback = Substitute.For<IVideoPlaybackService>();
        _ = playback.OpenAsync(objectId, "clip.mp4", bytes, Arg.Any<CancellationToken>()).Returns(true);
        MessageEntryViewModel entry = Create(objectId, _ => Task.FromResult<byte[]?>(bytes), playback);

        await entry.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await playback.Received(1).OpenAsync(objectId, "clip.mp4", bytes, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.False(entry.IsVideoOpening);
        Assert.False(entry.VideoOpenFailed);
    }

    [Fact]
    public async Task PrimaryAction_OnVideo_DownloadFails_DoesNotOpen()
    {
        IVideoPlaybackService playback = Substitute.For<IVideoPlaybackService>();
        MessageEntryViewModel entry = Create(Guid.NewGuid(), _ => Task.FromResult<byte[]?>(null), playback);

        await entry.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await playback.DidNotReceiveWithAnyArgs().OpenAsync(default, string.Empty, [], default).ConfigureAwait(true);
        Assert.True(entry.VideoOpenFailed);
        Assert.False(entry.IsVideoOpening);
    }

    [Fact]
    public async Task VideoPlaybackService_WritesUnderScopeTempDir_AndSweepDeletesIt()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-video-test-" + Guid.NewGuid().ToString("N"));
        string? launched = null;
        try
        {
            VideoPlaybackService service = new(root, (path, _) =>
            {
                launched = path;
                return Task.FromResult(true);
            });

            Assert.True(await service.OpenAsync(Guid.NewGuid(), "clip.mp4", [9, 9]).ConfigureAwait(true));
            Assert.NotNull(launched);
            Assert.StartsWith(service.OpenRoot, launched, StringComparison.Ordinal);
            Assert.True(File.Exists(launched));

            service.SweepTemporaryCopies();

            Assert.False(Directory.Exists(service.OpenRoot));
            Assert.True(Directory.Exists(root));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task VideoPlaybackService_LaunchFails_RemovesCopy_AndReturnsFalse()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-video-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            VideoPlaybackService service = new(root, (_, _) => Task.FromResult(false));
            Assert.False(await service.OpenAsync(Guid.NewGuid(), "clip.mp4", [1]).ConfigureAwait(true));
            Assert.Empty(Directory.EnumerateFiles(service.OpenRoot, "*", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("..\\..\\evil.mp4", "evil.mp4")]
    [InlineData("..", "video")]
    [InlineData("", "video")]
    public void VideoPlaybackService_SanitizesPathTraversalFileName(string input, string expected)
        => Assert.Equal(expected, VideoPlaybackService.SanitizeFileName(input));

    [Fact]
    public async Task Picker_RejectsFileOver50Mb_BeforeOpening_AndAcceptsExactly50Mb()
    {
        IStorageFile big = FakeFile("big.mp4", (ulong)ChatAttachmentPreview.MaxChatAttachmentBytes + 1);
        IStorageFile ok = FakeFile("ok.mp4", ChatAttachmentPreview.MaxChatAttachmentBytes);
        List<string> rejected = [];

        IReadOnlyList<PickedMediaFile> result = await DesktopFilePickerService
            .ReadMultipleStorageFilesAsync([big, ok], isImage: false, rejected.Add, "too large", CancellationToken.None)
            .ConfigureAwait(true);

        _ = Assert.Single(rejected);
        Assert.Equal("too large", rejected[0]);
        _ = await big.DidNotReceive().OpenReadAsync().ConfigureAwait(true);
        _ = await ok.Received(1).OpenReadAsync().ConfigureAwait(true);
        _ = Assert.Single(result);
    }

    [Fact]
    public async Task VideoCard_Renders_PlayGlyph_NotDocumentPlaceholder()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            () =>
            {
                MessageEntryViewModel entry = Create(Guid.NewGuid(), _ => Task.FromResult<byte[]?>(null), Substitute.For<IVideoPlaybackService>());
                AttachmentPreviewControl control = new() { DataContext = entry };
                Window window = HeadlessWindows.Track(new Window { Width = 400, Height = 400, Content = control });
                window.Show();
                try
                {
                    for (int i = 0; i < 4; i++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                    }

                    Button card = control.GetVisualDescendants().OfType<Button>().First(b => b.Name == "VideoCard");
                    Assert.True(card.IsVisible);
                    Assert.Contains(card.GetVisualDescendants(), v => v is Avalonia.Controls.PathIcon { Name: "VideoPlayGlyph" });
                    Assert.False(entry.ShowDocumentPlaceholderCard);
                }
                finally
                {
                    window.Close();
                }

                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static IStorageFile FakeFile(string name, ulong size)
    {
        IStorageFile file = Substitute.For<IStorageFile>();
        _ = file.Name.Returns(name);
        _ = file.GetBasicPropertiesAsync().Returns(Task.FromResult(new StorageItemProperties(size, null, null)));
        _ = file.OpenReadAsync().Returns(Task.FromResult<Stream>(new MemoryStream([1, 2, 3])));
        return file;
    }

    private static MessageEntryViewModel Create(Guid objectId, Func<Guid, Task<byte[]?>> download, IVideoPlaybackService playback)
    {
        ChatAttachmentPreview attachment = ChatAttachmentPreview.Create(objectId, "clip.mp4", "video/mp4", 2048);
        return new MessageEntryViewModel(
            Guid.NewGuid(), false, false, true, true, false, false,
            "An", "A", 1, string.Empty, false, string.Empty, false, string.Empty, string.Empty,
            [], "10:00", false, string.Empty, string.Empty, false, string.Empty, string.Empty, string.Empty, string.Empty,
            new RelayCommand(() => { }),
            new RelayCommand(() => { }),
            new RelayCommand<string>(_ => { }),
            attachment: attachment,
            isAttachmentPreviewLoaded: true,
            downloadObjectBytes: download,
            videoPlayback: playback);
    }
}
