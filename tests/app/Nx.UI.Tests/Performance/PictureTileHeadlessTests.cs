// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.SharedMedia;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>The tile on screen takes the picture that finishes loading.</summary>
[Collection("Headless")]
public sealed class PictureTileHeadlessTests
{
    [Fact]
    public async Task TheTileOnScreen_TakesThePictureThatFinishesLoading()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                QueuedUIDispatcher ui = new();
                SectionScene scene = new(1, 0, 1, ui);
                await using (scene.ConfigureAwait(true))
                {
                    TaskCompletionSource<byte[]?> download = new();
                    _ = scene.Session.Objects.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(download.Task);
                    await scene.Workspace.InitializeAsync().ConfigureAwait(true);
                    ui.RunAll();
                    PhotosVideosSectionView view = new() { DataContext = scene.Workspace };
                    Window window = HeadlessWindows.Track(new Window { Width = 320, Height = 400, Content = view });
                    window.Show();
                    try
                    {
                        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(new ChatMessageItem
                        {
                            MessageId = Guid.CreateVersion7(),
                            RoomId = SectionScene.InternalId(0),
                            RoomSeq = 2,
                            ModSeq = 2,
                            SenderId = Guid.Parse("01930000-0000-7000-8000-000000000003"),
                            SenderName = "Đồng nghiệp",
                            Attachment = ChatAttachmentPreview.Create(Guid.CreateVersion7(), "anh.png", "image/png", 2),
                            CreatedAtUtc = SectionScene.Now,
                        });
                        Pump(ui);
                        ThumbnailImage tile = view.GetVisualDescendants().OfType<ThumbnailImage>().Single();
                        Assert.False(tile.IsVisible);

                        byte[] picture = [4, 2];
                        download.SetResult(picture);
                        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
                        while (tile.Bytes is null)
                        {
                            await Task.Delay(5, timeout.Token).ConfigureAwait(true);
                            Pump(ui);
                        }

                        Assert.Same(picture, tile.Bytes);
                        Assert.Same(tile, view.GetVisualDescendants().OfType<ThumbnailImage>().Single());
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static void Pump(QueuedUIDispatcher ui)
    {
        for (int i = 0; i < 4; i++)
        {
            ui.RunAll();
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }
}
