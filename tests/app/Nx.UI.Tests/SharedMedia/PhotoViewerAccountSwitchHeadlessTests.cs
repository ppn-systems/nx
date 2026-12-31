// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Workspace;
using Nx.UI.Components.Windows;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>The desktop viewer window belongs to the account it was opened in.</summary>
[Collection("Headless")]
public sealed class PhotoViewerAccountSwitchHeadlessTests
{
    [Fact]
    public async Task AnotherAccount_ClosesTheViewerWindow_AndOpensItsOwn()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 22, 3, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time);
                await using (shell.ConfigureAwait(true))
                {
                    WorkspaceView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 840, Content = view });
                    window.Show();
                    try
                    {
                        WorkspaceViewModel first = shell.ActiveWorkspace!;
                        PhotoViewerViewModel firstViewer = first.MessageTimeline.PhotoViewer;
                        Open(firstViewer);
                        PhotoViewerWindow firstWindow = Assert.Single(window.OwnedWindows.OfType<PhotoViewerWindow>());

                        await shell.AttachSessionAsync(ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions)).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();

                        Assert.NotSame(first, shell.ActiveWorkspace);
                        Assert.False(firstViewer.IsOpen);
                        Assert.Empty(window.OwnedWindows.OfType<PhotoViewerWindow>());

                        PhotoViewerViewModel secondViewer = shell.ActiveWorkspace!.MessageTimeline.PhotoViewer;
                        Open(secondViewer);

                        PhotoViewerWindow secondWindow = Assert.Single(window.OwnedWindows.OfType<PhotoViewerWindow>());
                        Assert.NotSame(firstWindow, secondWindow);
                        Assert.Same(secondViewer, ((Control)secondWindow.Content!).DataContext);
                        secondViewer.IsOpen = false;
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    // Headless has no desktop lifetime, so the window of its own is asked for here.
    private static void Open(PhotoViewerViewModel viewer)
    {
        viewer.UseExternalWindow = true;
        Guid messageId = Guid.CreateVersion7();
        viewer.Open("Team", [new PhotoFilmstripItemViewModel(messageId, Guid.Empty, "a.png", "Anna", "A", 0, "d", "d", "t", null, 0, false, static _ => { })], messageId);
        Dispatcher.UIThread.RunJobs();
    }
}
