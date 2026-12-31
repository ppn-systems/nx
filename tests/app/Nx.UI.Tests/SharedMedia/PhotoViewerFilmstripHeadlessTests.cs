// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.SharedMedia;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>The strip of the photo viewer shows the picture on the stage, and reads only what it shows.</summary>
[Collection("Headless")]
public sealed class PhotoViewerFilmstripHeadlessTests
{
    private const int Count = 200;

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(Count - 1)]
    public Task Opening_ShowsTheSelectedTile_AndReadsOnlyTheTilesNearIt(int index)
        => OnUiAsync(async () =>
        {
            Scene scene = new();
            Window window = Show(scene.View);
            try
            {
                scene.Open(index);
                await scene.SettleOnAsync(index).ConfigureAwait(true);

                Assert.All(scene.Read, read => Assert.InRange(read, index - 15, index + 15));
                Assert.Contains(index, scene.Read);
            }
            finally
            {
                window.Close();
            }
        });

    // The window of the desktop viewer is made after the viewer was opened.
    [Fact]
    public Task AViewMadeAfterTheViewerOpened_ShowsTheSelectedTile()
        => OnUiAsync(async () =>
        {
            Scene scene = new(withView: false);
            scene.Open(150);
            PhotoViewerView view = scene.MakeView();
            Window window = Show(view);
            try
            {
                await scene.SettleOnAsync(150).ConfigureAwait(true);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task MovingByKey_KeepsTheSelectedTileInSight()
        => OnUiAsync(async () =>
        {
            Scene scene = new();
            Window window = Show(scene.View);
            try
            {
                scene.Open(100);
                await scene.SettleOnAsync(100).ConfigureAwait(true);

                for (int i = 101; i <= 112; i++)
                {
                    scene.Press(Key.Right);
                    await scene.SettleOnAsync(i).ConfigureAwait(true);
                }

                for (int i = 111; i >= 90; i--)
                {
                    scene.Press(Key.Left);
                    await scene.SettleOnAsync(i).ConfigureAwait(true);
                }
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task ATileAlreadyInSight_DoesNotMoveTheStrip()
        => OnUiAsync(async () =>
        {
            Scene scene = new();
            Window window = Show(scene.View);
            try
            {
                scene.Open(100);
                await scene.SettleOnAsync(100).ConfigureAwait(true);
                Vector before = scene.Strip.Offset;

                scene.Press(Key.Left);
                await scene.SettleOnAsync(99).ConfigureAwait(true);

                Assert.Equal(before, scene.Strip.Offset);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task AStripScrolledByHand_StaysThere_UntilTheSelectionChanges()
        => OnUiAsync(async () =>
        {
            Scene scene = new();
            Window window = Show(scene.View);
            try
            {
                scene.Open(0);
                await scene.SettleOnAsync(0).ConfigureAwait(true);

                scene.Strip.Offset = new Vector(0, 5000);
                await RunAsync().ConfigureAwait(true);
                double put = scene.Strip.Offset.Y;
                window.Height = 650;
                scene.Viewer.ZoomInCommand.Execute(null);
                scene.Viewer.SelectedPhoto!.ImageBytes = Png(20, 20);
                await RunAsync().ConfigureAwait(true);
                Assert.Equal(put, scene.Strip.Offset.Y);

                // Also when the view is taken off the screen and put back, as a change of layout does.
                window.Content = null;
                await RunAsync().ConfigureAwait(true);
                window.Content = scene.View;
                await RunAsync().ConfigureAwait(true);
                Assert.Equal(put, scene.Strip.Offset.Y);

                scene.Press(Key.Right);
                await scene.SettleOnAsync(1).ConfigureAwait(true);
            }
            finally
            {
                window.Close();
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ACollapsedStripOpenedLater_ShowsTheSelectedTile(bool movedWhileCollapsed)
        => OnUiAsync(async () =>
        {
            Scene scene = new();
            Window window = Show(scene.View);
            try
            {
                if (movedWhileCollapsed)
                {
                    scene.Open(10);
                    await scene.SettleOnAsync(10).ConfigureAwait(true);
                    scene.Viewer.ToggleFilmstripCommand.Execute(null);
                    await RunAsync().ConfigureAwait(true);
                    scene.Viewer.SelectPhotoById(scene.Photos[150].MessageId);
                }
                else
                {
                    scene.Viewer.ToggleFilmstripCommand.Execute(null);
                    scene.Open(150);
                }

                await RunAsync().ConfigureAwait(true);
                scene.Viewer.ToggleFilmstripCommand.Execute(null);

                await scene.SettleOnAsync(150).ConfigureAwait(true);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task AReadStillWaiting_IsNotMade_WhenItsTileScrollsAway()
        => OnUiAsync(async () =>
        {
            Scene scene = new(holdReads: true);
            Window window = Show(scene.View);
            try
            {
                scene.Open(0);
                await RunAsync().ConfigureAwait(true);
                Assert.Equal(4, scene.Read.Count);

                scene.Strip.Offset = new Vector(0, scene.Strip.Extent.Height);
                await RunAsync().ConfigureAwait(true);
                scene.Release();
                await WaitAsync(() => scene.Photos[^1].HasThumbnail).ConfigureAwait(true);
                await RunAsync().ConfigureAwait(true);

                // The four under way, then those at the far end: none of the others at the start had its turn.
                Assert.All(scene.Read.Skip(4), static read => Assert.InRange(read, Count - 20, Count - 1));
            }
            finally
            {
                scene.Release();
                window.Close();
            }
        });

    [Fact]
    public Task AWaitingTileThatLeavesTheView_CancelsItsRead()
        => OnUiAsync(async () =>
        {
            CancellationToken asked = default;
            TaskCompletionSource<byte[]?> read = new();
            ThumbnailImage tile = new() { DecodeWidth = 50, Width = 50, Height = 50, IsNear = true };
            StackPanel panel = new() { Children = { tile } };
            Window window = Show(panel);
            try
            {
                tile.ReadBytes = token =>
                {
                    asked = token;
                    return read.Task;
                };
                Assert.False(asked.IsCancellationRequested);

                _ = panel.Children.Remove(tile);
                await RunAsync().ConfigureAwait(true);

                Assert.True(asked.IsCancellationRequested);
            }
            finally
            {
                read.SetResult(null);
                window.Close();
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReadsStillWaiting_AreNotMade_OnceTheViewerClosesOrOpensAgain(bool reopened)
        => OnUiAsync(async () =>
        {
            Scene scene = new(withView: false, holdReads: true);
            scene.Open(Count - 1);
            // The neighbour of the one opened has one of the four turns; three tiles take the rest, two more wait.
            List<Task<byte[]?>> tiles = [.. scene.Photos.Take(5).Select(static p => p.ReadBytes!(CancellationToken.None))];
            scene.Viewer.SelectPhotoById(scene.Photos[100].MessageId);
            Assert.Equal([Count - 2, 0, 1, 2], scene.Read);

            if (reopened)
            {
                scene.Viewer.Open("phòng", [Photo(scene.Viewer)], Guid.Empty);
            }
            else
            {
                scene.Viewer.CloseCommand.Execute(null);
            }

            scene.Release();
            foreach (Task<byte[]?> tile in tiles.Skip(3))
            {
                _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tile).ConfigureAwait(true);
            }

            Assert.Equal([Count - 2, 0, 1, 2], scene.Read);
        });

    private sealed class Scene
    {
        private readonly byte[] _picture = Png(100, 100);
        private readonly TaskCompletionSource _turn = new();
        private PhotoViewerView? _view;

        public Scene(bool withView = true, bool holdReads = false)
        {
            if (!holdReads)
            {
                _turn.SetResult();
            }

            this.Viewer = new PhotoViewerViewModel(
                new LocalizationService(),
                static _ => Task.FromResult<byte[]?>(null),
                async photo =>
                {
                    this.Read.Add(this.Photos!.IndexOf(photo));
                    await _turn.Task.ConfigureAwait(true);
                    return [.. _picture];
                },
                static _ => Task.FromResult<(int Count, bool LikedByMe)?>(null),
                static _ => { },
                static _ => Task.CompletedTask,
                static _ => Task.CompletedTask);
            this.Photos = [.. Enumerable.Range(0, Count).Select(_ => Photo(this.Viewer))];
            if (withView)
            {
                _ = this.MakeView();
            }
        }

        public PhotoViewerViewModel Viewer { get; }

        public List<PhotoFilmstripItemViewModel> Photos { get; }

        // Which pictures were asked of the device, by their place in the strip.
        public List<int> Read { get; } = [];

        public PhotoViewerView View => _view!;

        public ScrollViewer Strip => _view!.FindControl<ScrollViewer>("FilmstripScroller")!;

        public PhotoViewerView MakeView() => _view = new PhotoViewerView { DataContext = this.Viewer };

        public void Open(int index) => this.Viewer.Open("phòng", this.Photos, this.Photos[index].MessageId);

        public void Release() => _ = _turn.TrySetResult();

        public void Press(Key key) => this.View.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });

        public async Task SettleOnAsync(int index)
        {
            await WaitAsync(() => this.IsInSight(index) && this.Photos[index].HasThumbnail).ConfigureAwait(true);
            await RunAsync().ConfigureAwait(true);
            Assert.True(this.IsInSight(index));
        }

        private bool IsInSight(int index)
        {
            ScrollViewer strip = this.Strip;
            ThumbnailImage? tile = strip.GetVisualDescendants().OfType<ThumbnailImage>()
                .SingleOrDefault(t => ReferenceEquals(t.DataContext, this.Photos[index]));
            return tile?.GetVisualParent()?.GetVisualParent() is Control { Bounds.Height: > 0 } frame
                && strip.IsEffectivelyVisible
                && frame.TranslatePoint(default, strip) is { } at
                && at.Y >= -0.5
                && at.Y + frame.Bounds.Height <= strip.Viewport.Height + 0.5;
        }
    }

    private static PhotoFilmstripItemViewModel Photo(PhotoViewerViewModel viewer)
        => new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "anh.png",
            "An",
            "A",
            0,
            "2026-12-18",
            "18/12",
            "04:00",
            null,
            0,
            false,
            viewer.SelectPhotoById);

    private static Window Show(Control content)
    {
        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 700, Content = content });
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static async Task RunAsync()
    {
        for (int i = 0; i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5).ConfigureAwait(true);
        }
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
            {
                return;
            }

            await Task.Delay(10, timeout.Token).ConfigureAwait(true);
        }
    }

    private static async Task OnUiAsync(Func<Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                await body().ConfigureAwait(true);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static byte[] Png(int width, int height)
    {
        using WriteableBitmap bitmap = new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using MemoryStream ms = new();
        bitmap.Save(ms, new PngBitmapEncoderOptions());
        return ms.ToArray();
    }
}
