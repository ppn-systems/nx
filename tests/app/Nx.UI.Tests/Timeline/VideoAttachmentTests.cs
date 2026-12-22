// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
using Nx.Shell.Services.Storage;
using Nx.UI.Components.Controls;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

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

    private const string ScopeA = "0123456789abcdef";
    private const string ScopeB = "fedcba9876543210";

    [Fact]
    public async Task VideoPlaybackService_WritesUnderScopeDir_SweepScopeKeepsOtherScopesAndWorkspaceData()
    {
        string scopes = NewScopesRoot();
        try
        {
            List<string> launched = [];
            VideoPlaybackService factory = new(scopes, (path, _) =>
            {
                launched.Add(path);
                return Task.FromResult(true);
            });
            string keep = Path.Combine(scopes, ScopeA, "workspace.db");
            _ = Directory.CreateDirectory(Path.Combine(scopes, ScopeA));
            await File.WriteAllBytesAsync(keep, [7]).ConfigureAwait(true);

            Assert.True(await factory.ForScope(ScopeA).OpenAsync(Guid.NewGuid(), "a.mp4", [1]).ConfigureAwait(true));
            Assert.True(await factory.ForScope(ScopeB).OpenAsync(Guid.NewGuid(), "b.mp4", [2]).ConfigureAwait(true));
            Assert.StartsWith(Path.Combine(scopes, ScopeA, "video-open") + Path.DirectorySeparatorChar, launched[0], StringComparison.Ordinal);
            Assert.StartsWith(Path.Combine(scopes, ScopeB, "video-open") + Path.DirectorySeparatorChar, launched[1], StringComparison.Ordinal);

            factory.ForScope(ScopeA).SweepTemporaryCopies();

            Assert.False(Directory.Exists(Path.Combine(scopes, ScopeA, "video-open")));
            Assert.True(File.Exists(launched[1]));
            Assert.True(File.Exists(keep));
        }
        finally
        {
            DeleteIfExists(scopes);
        }
    }

    [Fact]
    public async Task VideoPlaybackService_SweepAllScopes_RemovesEveryScopeVideoDir_ButNothingElse()
    {
        string scopes = NewScopesRoot();
        try
        {
            VideoPlaybackService factory = new(scopes, (_, _) => Task.FromResult(true));
            _ = await factory.ForScope(ScopeA).OpenAsync(Guid.NewGuid(), "a.mp4", [1]).ConfigureAwait(true);
            _ = await factory.ForScope(ScopeB).OpenAsync(Guid.NewGuid(), "b.mp4", [2]).ConfigureAwait(true);
            string keep = Path.Combine(scopes, ScopeB, "workspace.db");
            await File.WriteAllBytesAsync(keep, [7]).ConfigureAwait(true);

            factory.SweepAllScopes();

            Assert.False(Directory.Exists(Path.Combine(scopes, ScopeA, "video-open")));
            Assert.False(Directory.Exists(Path.Combine(scopes, ScopeB, "video-open")));
            Assert.True(File.Exists(keep));
        }
        finally
        {
            DeleteIfExists(scopes);
        }
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("")]
    [InlineData("ABCDEF0123456789")]
    public void VideoPlaybackService_ForScope_RejectsInvalidScopeKey(string key)
    {
        VideoPlaybackService factory = new(NewScopesRoot(), (_, _) => Task.FromResult(true));
        _ = Assert.Throws<ArgumentException>(() => factory.ForScope(key));
    }

    [Fact]
    public async Task VideoPlaybackService_OnUnix_CreatesOwnerOnlyFoldersAndFiles()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string scopes = NewScopesRoot();
        try
        {
            string? launched = null;
            VideoPlaybackService factory = new(scopes, (path, _) =>
            {
                launched = path;
                return Task.FromResult(true);
            });

            _ = await factory.ForScope(ScopeA).OpenAsync(Guid.NewGuid(), "clip.mp4", [1, 2]).ConfigureAwait(true);

            Assert.NotNull(launched);
            UnixFileMode ownerOnlyFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            string copyFolder = Path.GetDirectoryName(launched)!;
            Assert.Equal(ownerOnlyFolder, File.GetUnixFileMode(Path.Combine(scopes, ScopeA, "video-open")));
            Assert.Equal(ownerOnlyFolder, File.GetUnixFileMode(copyFolder));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(launched));
        }
        finally
        {
            DeleteIfExists(scopes);
        }
    }

    [Fact]
    public async Task VideoPlaybackService_LaunchFails_RemovesCopy_AndReturnsFalse()
    {
        string scopes = NewScopesRoot();
        try
        {
            VideoPlaybackService factory = new(scopes, (_, _) => Task.FromResult(false));
            Assert.False(await factory.ForScope(ScopeA).OpenAsync(Guid.NewGuid(), "clip.mp4", [1]).ConfigureAwait(true));
            Assert.Empty(Directory.EnumerateFiles(Path.Combine(scopes, ScopeA, "video-open"), "*", SearchOption.AllDirectories));
        }
        finally
        {
            DeleteIfExists(scopes);
        }
    }

    /// <summary>Awaits the shell's attach (started by the factory, whose task it does not expose) through <c>PropertyChanged</c>, not by polling.</summary>
    private static async Task WaitForActiveWorkspaceAsync(Nx.UI.ViewModels.Shell.AppShellViewModel shell)
    {
        TaskCompletionSource attached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (shell.ActiveWorkspace is not null)
            {
                _ = attached.TrySetResult();
            }
        }

        shell.PropertyChanged += OnChanged;
        try
        {
            if (shell.ActiveWorkspace is null)
            {
                await attached.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }
        }
        finally
        {
            shell.PropertyChanged -= OnChanged;
        }
    }

    [Fact]
    public async Task Shell_SignOutOfScope_SweepsOnlyThatScopesCopies()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                IVideoPlaybackFactory factory = Substitute.For<IVideoPlaybackFactory>();
                Dictionary<string, IVideoPlaybackService> services = [];
                _ = factory.ForScope(Arg.Any<string>()).Returns(call =>
                {
                    string key = call.Arg<string>();
                    if (!services.TryGetValue(key, out IVideoPlaybackService? service))
                    {
                        service = Substitute.For<IVideoPlaybackService>();
                        services[key] = service;
                    }

                    return service;
                });
                Nx.UI.ViewModels.Shell.AppShellViewModel shell = ShowcaseShellFactory.Create(new Nx.UI.Showcase.Fakes.SynchronousUIDispatcher(), videoPlayback: factory);
                await using (shell.ConfigureAwait(true))
                {
                    await WaitForActiveWorkspaceAsync(shell).ConfigureAwait(true);

                    string scopeKey = shell.ActiveWorkspace!.Account.ScopeKey;
                    string other = scopeKey == ScopeA ? ScopeB : ScopeA;
                    IVideoPlaybackService otherService = factory.ForScope(other);

                    await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

                    factory.ForScope(scopeKey).Received(1).SweepTemporaryCopies();
                    otherService.DidNotReceive().SweepTemporaryCopies();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task Shell_NotifyFileRejected_ShowsLocalizedToast_InViAndEn()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            () =>
            {
                Nx.UI.Core.Localization.LocalizationService loc = new();
                Nx.UI.ViewModels.Shell.AppShellViewModel shell = ShowcaseShellFactory.Create(new Nx.UI.Showcase.Fakes.SynchronousUIDispatcher(), localization: loc, startInWorkspace: false);

                shell.NotifyFileRejected(loc.AttachmentTooLarge);

                Assert.True(shell.Toast.IsVisible);
                Assert.Equal(loc.AttachmentRejectedTitle, shell.Toast.Title);
                Assert.Equal(loc.AttachmentTooLarge, shell.Toast.Subtitle);
                Assert.Contains("50 MB", shell.Toast.Subtitle, StringComparison.Ordinal);
                Assert.False(string.IsNullOrWhiteSpace(shell.Toast.Title));
                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static string NewScopesRoot() => Path.Combine(Path.GetTempPath(), "nx-video-test-" + Guid.NewGuid().ToString("N"));

    private static void DeleteIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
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
                    Assert.True(entry.ShowAttachmentPreviewArea);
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
