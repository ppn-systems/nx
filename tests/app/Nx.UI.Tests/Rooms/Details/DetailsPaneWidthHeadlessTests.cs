// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Rooms.Details;

[Collection("Headless")]
public sealed class DetailsPaneWidthHeadlessTests
{
    [Fact]
    public Task DetailsPaneHost_HasTheSameBoundsOnOverviewAndEveryMediaPage_At1920()
        => AssertEveryPage(1920, DetailsPaneWidths.Panel);

    [Fact]
    public Task DetailsPaneHost_At1000Wide_UsesLegacyMinimumOnEveryPage()
        => AssertEveryPage(1000, DetailsPaneWidths.LegacyMinimum);

    private static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task AssertEveryPage(double windowWidth, double expectedWidth)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(
                    new FakeSynchronousUIDispatcher(),
                    time,
                    startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = windowWidth,
                        Height = 1000,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Dark,
                    });
                    window.Show();
                    try
                    {
                        Settle();

                        WorkspaceViewModel? workspace = shell.ActiveWorkspace;
                        Assert.NotNull(workspace);
                        Assert.True(workspace.ConversationList.Conversations.Count > 0);
                        workspace.ConversationList.SelectedConversation ??= workspace.ConversationList.Conversations[0];
                        Settle();
                        Assert.True(workspace.Navigation.IsDetailsPaneOpen);

                        Control? details = view.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "DetailsPaneHost");
                        Control? timeline = view.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "TimelinePaneHost");
                        Assert.NotNull(details);
                        Assert.NotNull(timeline);
                        Assert.True(details.IsVisible);

                        Action[] pages =
                        [
                            () => { },
                            () => workspace.Room.DetailsDrawer.OpenPhotosVideosCommand.Execute(null),
                            () => workspace.Room.DetailsDrawer.OpenFilesCommand.Execute(null),
                            () => workspace.Room.DetailsDrawer.OpenLinksCommand.Execute(null),
                        ];

                        double overviewX = 0;
                        double timelineWidth = 0;
                        for (int i = 0; i < pages.Length; i++)
                        {
                            pages[i]();
                            Settle();
                            if (i == 0)
                            {
                                overviewX = details.Bounds.X;
                                timelineWidth = timeline.Bounds.Width;
                            }

                            Assert.Equal(expectedWidth, details.Bounds.Width);
                            Assert.Equal(overviewX, details.Bounds.X);
                            Assert.Equal(timelineWidth, timeline.Bounds.Width);
                        }
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            default).ConfigureAwait(true);
    }
}
