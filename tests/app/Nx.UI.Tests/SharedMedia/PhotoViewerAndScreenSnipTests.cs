// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Components.Windows;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

[Collection("Headless")]
public sealed partial class PhotoViewerAndScreenSnipTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 4, 0, 0, TimeSpan.Zero));
    private readonly SynchronousUIDispatcher _dispatcher = new();
    private readonly LocalizationService _loc = new();

    [Fact]
    public async Task PhotoViewerWindow_SharingBlockedRoom_ExcludesItsWindowFromCaptureAndLiftsItWhenUnblocked()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        List<bool> calls = await headless.Dispatch(
            async () =>
            {
                List<bool> recorded = [];
                AppShellViewModel shell = ShowcaseShellFactory.Create(_dispatcher, _time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    ShowcaseWorkspaceSession session = new(_time);
                    await using (session.ConfigureAwait(true))
                    {
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                        PhotoViewerViewModel viewer = shell.ActiveWorkspace!.MessageTimeline.PhotoViewer;
                        viewer.IsSharingBlocked = true;
                        PhotoViewerWindow window = new(viewer, (_, isProtected) => recorded.Add(isProtected));
                        window.Show();
                        try
                        {
                            viewer.IsSharingBlocked = false;
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }

                return recorded;
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal([true, false], calls);
    }

    [Fact]
    public void AllAxamlDynamicResources_AreDefinedInThemeResourcesOrIcons()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Directory.Packages.props")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        string componentsDir = Path.Combine(dir.FullName, "ui", "Nx.UI.Components");
        HashSet<string> definedKeys = new(StringComparer.Ordinal);

        foreach (string themeFile in Directory.EnumerateFiles(Path.Combine(componentsDir, "Themes"), "*.axaml"))
        {
            string themeContent = File.ReadAllText(themeFile);
            foreach (Match m in DefinedKeyRegex().Matches(themeContent))
            {
                _ = definedKeys.Add(m.Groups[1].Value);
            }
        }

        List<string> missing = [];
        foreach (string axamlFile in Directory.EnumerateFiles(componentsDir, "*.axaml", SearchOption.AllDirectories))
        {
            string normalized = axamlFile.Replace('\\', '/');
            if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string content = File.ReadAllText(axamlFile);
            foreach (Match m in UsedDynamicResourceRegex().Matches(content))
            {
                string key = m.Groups[1].Value;
                if (!definedKeys.Contains(key))
                {
                    missing.Add($"{Path.GetRelativePath(dir.FullName, axamlFile).Replace('\\', '/')}: {key}");
                }
            }
        }

        Assert.True(
            missing.Count == 0,
            $"Undefined DynamicResource keys found in AXAML:{Environment.NewLine}{string.Join(Environment.NewLine, missing)}");
    }

    [GeneratedRegex(@"x:Key=""(Nx\.[^""]+)""")]
    private static partial Regex DefinedKeyRegex();

    [GeneratedRegex(@"DynamicResource\s+(Nx\.[A-Za-z0-9_.]+)")]
    private static partial Regex UsedDynamicResourceRegex();

    [Fact]
    public async Task PhotoViewer_ClickingMessageImageOrDetailsThumbnail_GroupsByDate_Zooms_Likes_CopiesAndNavigates()
    {
        ShowcaseWorkspaceSession session = new(_time);
        InMemoryClipboardService clipboard = new();

        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(
                session,
                _dispatcher,
                _loc,
                new InMemoryFilePickerService(),
                _time,
                clipboardImageWriter: bytes => clipboard.SetImageAsync(bytes),
                clipboardMediaProvider: () => clipboard.GetMediaFilesAsync());

            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);

                // Select "Truyền thông & Sự kiện" (3 images across 3 dates).
                Guid designRoomId = Guid.Parse("01930000-0000-7000-8000-000000001004");
                await vm.SelectRoomAsync(designRoomId).ConfigureAwait(true);

                MessageEntryViewModel[] imageMsgs =
                [
                    .. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Where(static m => m.IsImageAttachment),
                ];
                Assert.Equal(3, imageMsgs.Length);
                Assert.NotNull(imageMsgs[^1].OpenImagePreviewCommand);

                // Click latest image in message bubble -> opens PhotoViewer with 3 date groups.
                imageMsgs[^1].OpenImagePreviewCommand!.Execute(null);
                Assert.True(vm.MessageTimeline.PhotoViewer.IsOpen);
                Assert.Equal(3, vm.MessageTimeline.PhotoViewer.AllPhotos.Count);
                Assert.Equal(3, vm.MessageTimeline.PhotoViewer.DateGroups.Count);
                Assert.Equal("3 / 3", vm.MessageTimeline.PhotoViewer.PositionText);
                Assert.True(vm.MessageTimeline.PhotoViewer.CanGoPrevious);
                Assert.False(vm.MessageTimeline.PhotoViewer.CanGoNext);

                // Navigate Previous -> Next.
                vm.MessageTimeline.PhotoViewer.PreviousPhotoCommand.Execute(null);
                Assert.Equal("2 / 3", vm.MessageTimeline.PhotoViewer.PositionText);
                Assert.True(vm.MessageTimeline.PhotoViewer.CanGoNext);

                vm.MessageTimeline.PhotoViewer.NextPhotoCommand.Execute(null);
                Assert.Equal("3 / 3", vm.MessageTimeline.PhotoViewer.PositionText);

                // Zoom in/out/rotate/reset.
                vm.MessageTimeline.PhotoViewer.ZoomInCommand.Execute(null);
                Assert.Equal("125%", vm.MessageTimeline.PhotoViewer.ZoomPercentageText);
                vm.MessageTimeline.PhotoViewer.RotateRightCommand.Execute(null);
                Assert.Equal(90.0, vm.MessageTimeline.PhotoViewer.RotationDegrees);
                vm.MessageTimeline.PhotoViewer.ResetZoomCommand.Execute(null);
                Assert.Equal("100%", vm.MessageTimeline.PhotoViewer.ZoomPercentageText);
                Assert.Equal(0.0, vm.MessageTimeline.PhotoViewer.RotationDegrees);

                // Quick Like toggles reaction count.
                await vm.MessageTimeline.PhotoViewer.ToggleLikeCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.MessageTimeline.PhotoViewer.SelectedPhoto!.LikedByMe);
                Assert.Equal(1, vm.MessageTimeline.PhotoViewer.SelectedPhoto.LikeCount);

                // Copy image places PNG onto clipboard so Ctrl+V can paste it into composer.
                await vm.MessageTimeline.PhotoViewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);
                bool pasted = await vm.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync().ConfigureAwait(true);
                Assert.True(pasted);
                Assert.True(vm.MessageComposer.Attachments.HasPendingAttachment);
                vm.MessageComposer.Attachments.ClearPendingAttachmentCommand.Execute(null);

                vm.MessageTimeline.PhotoViewer.CloseCommand.Execute(null);
                Assert.False(vm.MessageTimeline.PhotoViewer.IsOpen);

                // Clicking thumbnail inside Details Drawer re-opens PhotoViewer on that photo.
                Assert.NotEmpty(vm.MessageTimeline.SharedMedia.PhotosVideosPreview);
                vm.MessageTimeline.SharedMedia.PhotosVideosPreview[0].OpenItemCommand.Execute(null);
                Assert.True(vm.MessageTimeline.PhotoViewer.IsOpen);
            }
        }
    }

    [Fact]
    public async Task HeadlessPhotoViewerAndScreenSnipOverlay_CropRegion_Annotations_AndChooseServerWideLayout()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 4, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(),
                    time,
                    startInWorkspace: false);

                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = new()
                    {
                        Width = 1320,
                        Height = 840,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Dark,
                    };

                    window.Show();
                    try
                    {
                        Pump(3);

                        // 1. ChooseServerView outer card stretches wider than 950px on 1320px window.
                        ChooseServerView? chooseView = view.GetVisualDescendants().OfType<ChooseServerView>().FirstOrDefault();
                        Assert.NotNull(chooseView);
                        Border? mainCard = chooseView.GetVisualDescendants().OfType<Border>().FirstOrDefault(static b => b.CornerRadius == new CornerRadius(16));
                        Assert.NotNull(mainCard);
                        Assert.True(mainCard.Bounds.Width > 950.0, $"Expected widened ChooseServer card > 950px, actual {mainCard.Bounds.Width}.");

                        // 2. Enter showcase workspace and test sidebar trimming + PhotoViewerWindow.
                        shell.ChooseServer.EnterShowcaseCommand.Execute(null);
                        Pump(3);

                        await shell.ActiveWorkspace!.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                        Pump(2);
                        ConversationListView convList = view.GetVisualDescendants().OfType<ConversationListView>().First();
                        TextBlock? lanAnhTitle = convList.GetVisualDescendants()
                            .OfType<TextBlock>()
                            .FirstOrDefault(static tb => string.Equals(tb.Text, "Chị Lan Anh (Công ty Minh Tâm)", StringComparison.Ordinal));
                        TextBlock? oneMinuteStamp = convList.GetVisualDescendants()
                            .OfType<TextBlock>()
                            .FirstOrDefault(static tb => string.Equals(tb.Text, "1 phút", StringComparison.Ordinal));
                        Assert.NotNull(lanAnhTitle);
                        Assert.NotNull(oneMinuteStamp);
                        Point titleRight = lanAnhTitle.TranslatePoint(new Point(lanAnhTitle.Bounds.Width, 0), convList)!.Value;
                        Point stampLeft = oneMinuteStamp.TranslatePoint(new Point(0, 0), convList)!.Value;
                        Assert.True(titleRight.X <= stampLeft.X, $"Expected sidebar title right ({titleRight.X}) <= timestamp left ({stampLeft.X}).");

                        await shell.ActiveWorkspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
                        Guid designRoomId = Guid.Parse("01930000-0000-7000-8000-000000001004");
                        await shell.ActiveWorkspace.SelectRoomAsync(designRoomId).ConfigureAwait(true);
                        shell.ActiveWorkspace.MessageTimeline.PhotoViewer.UseExternalWindow = true;
                        MessageEntryViewModel imgMsg = shell.ActiveWorkspace.MessageTimeline.TimelineEntries
                            .OfType<MessageEntryViewModel>()
                            .First(static m => m.IsImageAttachment);
                        imgMsg.OpenImagePreviewCommand!.Execute(null);

                        PhotoViewerWindow pvWindow = new(shell.ActiveWorkspace.MessageTimeline.PhotoViewer);
                        pvWindow.Show();
                        try
                        {
                            Pump(3);

                            PhotoViewerView? pvView = pvWindow.GetVisualDescendants().OfType<PhotoViewerView>().FirstOrDefault();
                            Assert.NotNull(pvView);
                            ScrollViewer? stageScroller = pvView.FindControl<ScrollViewer>("ImageStageScroller");
                            Assert.NotNull(stageScroller);
                            Assert.Equal(ScrollBarVisibility.Disabled, stageScroller.HorizontalScrollBarVisibility);
                            foreach (PathIcon icon in pvView.GetVisualDescendants().OfType<PathIcon>())
                            {
                                Assert.NotNull(icon.Data);
                            }

                            using WriteableBitmap? photoViewerFrame = pvWindow.CaptureRenderedFrame();
                            Assert.NotNull(photoViewerFrame);
                        }
                        finally
                        {
                            pvWindow.Close();
                        }

                        // Single-photo room hides prev/next navigation arrows.
                        Guid backendRoomId = Guid.Parse("01930000-0000-7000-8000-000000001001");
                        await shell.ActiveWorkspace.SelectRoomAsync(backendRoomId).ConfigureAwait(true);
                        MessageEntryViewModel singleImgMsg = shell.ActiveWorkspace.MessageTimeline.TimelineEntries
                            .OfType<MessageEntryViewModel>()
                            .First(static m => m.IsImageAttachment);
                        singleImgMsg.OpenImagePreviewCommand!.Execute(null);
                        Assert.False(shell.ActiveWorkspace.MessageTimeline.PhotoViewer.HasMultiplePhotos);
                        shell.ActiveWorkspace.MessageTimeline.PhotoViewer.CloseCommand.Execute(null);

                        // 3. Test ScreenSnipOverlayControl crop region + red rectangle annotation + Esc cancel.
                        using WriteableBitmap sourceBitmap = new(new PixelSize(400, 300), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                        ScreenSnipOverlayControl snipControl = new(sourceBitmap, shell.L)
                        {
                            Width = 400,
                            Height = 300,
                        };

                        Window snipWindow = new()
                        {
                            Width = 400,
                            Height = 300,
                            Content = snipControl,
                        };
                        snipWindow.Show();
                        try
                        {
                            Pump(2);

                            byte[]? croppedBytes = null;
                            bool cancelled = false;
                            snipControl.SnipConfirmed += bytes => croppedBytes = bytes;
                            snipControl.SnipCancelled += () => cancelled = true;

                            snipControl.SetSelectionForTesting(new Rect(50, 40, 180, 120));
                            snipControl.AddStrokeForTesting(new ScreenSnipStroke(new Rect(60, 50, 80, 50)));
                            Pump(2);
                            snipControl.ConfirmSelection();

                            Assert.NotNull(croppedBytes);
                            using (MemoryStream ms = new(croppedBytes))
                            {
                                using Bitmap decoded = new(ms);
                                Assert.Equal(new PixelSize(180, 120), decoded.PixelSize);
                            }

                            snipControl.CancelSelection();
                            Assert.True(cancelled);
                        }
                        finally
                        {
                            snipWindow.Close();
                        }
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task OfficialZaloAndFacebookLogos_AreCropped256Square_AndRenderInOmnichannelBadges()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                using (Stream zaloStream = AssetLoader.Open(new Uri("avares://Nx.UI.Components/Assets/zalo.png")))
                using (Bitmap zaloBmp = new(zaloStream))
                {
                    Assert.Equal(new PixelSize(256, 256), zaloBmp.PixelSize);
                }

                using (Stream fbStream = AssetLoader.Open(new Uri("avares://Nx.UI.Components/Assets/facebook.png")))
                using (Bitmap fbBmp = new(fbStream))
                {
                    Assert.Equal(new PixelSize(256, 256), fbBmp.PixelSize);
                }

                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 4, 30, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(),
                    time,
                    startInWorkspace: true);

                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = new()
                    {
                        Width = 1320,
                        Height = 840,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Dark,
                    };

                    window.Show();
                    try
                    {
                        Pump(3);

                        await shell.ActiveWorkspace!.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                        Pump(2);

                        Assert.Equal("Z", shell.ActiveWorkspace.Room.ActiveRoomChannelBadge);

                        ConversationTimelineView timeline = view.GetVisualDescendants().OfType<ConversationTimelineView>().First();
                        AvatarBadgeControl headerAvatar = timeline.GetVisualDescendants().OfType<AvatarBadgeControl>().First();
                        Assert.True(headerAvatar.HasChannelBadgeImage);
                        Assert.NotNull(headerAvatar.ChannelBadgeBitmap);

                        ChannelLogoControl headerLogo = timeline.GetVisualDescendants().OfType<ChannelLogoControl>().Single();
                        Assert.True(headerLogo.IsVisible);
                        Assert.Equal("Z", headerLogo.BadgeText);

                        ConversationDetailsView details = view.GetVisualDescendants().OfType<ConversationDetailsView>().First();
                        string zaloName = shell.L.Get("ChannelNameZaloPersonal");
                        Assert.Equal(zaloName, shell.ActiveWorkspace.CustomerInfo.CustomerChannels.Rows[0].ChannelName);
                        Assert.Contains(details.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == zaloName);

                        ConversationListItemViewModel fbConv = shell.ActiveWorkspace.ConversationList.Conversations.First(static c => c.ChannelBadgeText == "M");
                        await shell.ActiveWorkspace.SelectRoomAsync(fbConv.RoomId).ConfigureAwait(true);
                        Pump(2);

                        Assert.Equal("M", shell.ActiveWorkspace.Room.ActiveRoomChannelBadge);
                        Assert.True(headerLogo.IsVisible);
                        Assert.Equal("M", headerLogo.BadgeText);
                        Assert.Equal(shell.L.Get("ChannelNameFacebookPage"), shell.ActiveWorkspace.CustomerInfo.CustomerChannels.Rows[0].ChannelName);
                        Assert.True(headerAvatar.HasChannelBadgeImage);
                        Assert.NotNull(headerAvatar.ChannelBadgeBitmap);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    // A render tick alone does not run the posted layout and binding jobs.
    private static void Pump(int frames)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(frames);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }
}
