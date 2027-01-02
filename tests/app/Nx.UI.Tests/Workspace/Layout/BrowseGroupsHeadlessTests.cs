// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Xunit;

namespace Nx.UI.Tests.Workspace.Layout;

[Collection("Headless")]
public sealed class BrowseGroupsHeadlessTests
{
    private static readonly Guid s_club = Guid.Parse("01930000-0000-7000-8000-000000007001");

    [Theory]
    [InlineData(1200)]
    [InlineData(390)]
    public async Task EntryPoint_FollowsThePermission_AlsoWhenItArrivesLater(int width)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                bool phone = width < 600;
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 844, Content = view });
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();
                        WorkspaceViewModel workspace = shell.ActiveWorkspace!;
                        workspace.BackToConversationListCommand.Execute(null);
                        FakeWorkspaceSession fake = (FakeWorkspaceSession)workspace.Session;
                        fake.SetCanJoinPublicChannels(false);
                        Dispatcher.UIThread.RunJobs();
                        // On a phone the entry stands in the "..." menu: "+" holds only what creates something.
                        Button more = view.GetVisualDescendants().OfType<Button>().First(static b => b.Name == "ConversationMoreButton");
                        Button desktop = view.GetVisualDescendants().OfType<Button>().First(static b => b.Name == "BrowseGroupsButton");

                        Button? item = null;
                        if (phone)
                        {
                            more.Flyout!.ShowAt(more);
                            Dispatcher.UIThread.RunJobs();
                            item = ((Control)((Flyout)more.Flyout).Content!).GetLogicalDescendants().OfType<Button>()
                                .First(static b => b.Name == "MobileBrowseGroupsItem");
                        }

                        Button entry = item ?? desktop;
                        Assert.False(entry.IsVisible);
                        Assert.False(desktop.IsVisible);

                        fake.SetCanJoinPublicChannels(true);
                        Dispatcher.UIThread.RunJobs();

                        Assert.True(entry.IsVisible);
                        Assert.Equal(!phone, desktop.IsVisible);

                        entry.Command!.Execute(entry.CommandParameter);
                        Dispatcher.UIThread.RunJobs();

                        Border overlay = view.GetVisualDescendants().OfType<Border>().First(static b => b.Name == "BrowseGroupsOverlay");
                        Assert.True(overlay.IsVisible);
                        Assert.False(((Flyout)more.Flyout!).IsOpen);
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
    public async Task DisposedWorkspace_SendsNoSearchThatWasStillWaiting()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        FakeWorkspaceSession fake = new(time);
        await using ConfiguredAsyncDisposable fakeScope = fake.ConfigureAwait(true);
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.Account.Returns(fake.Account);
        WorkspaceViewModel workspace = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
        await workspace.BrowseGroupsDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
        workspace.BrowseGroupsDialog.SearchQuery = "club";
        session.ClearReceivedCalls();
        session.RoomDirectory.ClearReceivedCalls();

        await workspace.DisposeAsync().ConfigureAwait(true);
        time.Advance(MemberSearch.Debounce);
        await workspace.BrowseGroupsDialog.Settled.ConfigureAwait(true);

        _ = await session.RoomDirectory.DidNotReceive().ListPublicChannelsAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JoiningFromTheDialog_OpensTheGroupInTheWorkspace()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher());
                await using (shell.ConfigureAwait(true))
                {
                    WorkspaceViewModel workspace = shell.ActiveWorkspace!;
                    await workspace.BrowseGroupsDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

                    await workspace.BrowseGroupsDialog.SelectCommand
                        .ExecuteAsync(workspace.BrowseGroupsDialog.Groups.Single(g => g.RoomId == s_club))
                        .ConfigureAwait(true);

                    Assert.False(workspace.BrowseGroupsDialog.IsOpen);
                    Assert.Equal(s_club, workspace.Room.ActiveRoomId);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
