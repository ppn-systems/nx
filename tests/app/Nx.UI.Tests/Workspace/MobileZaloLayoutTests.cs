// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Workspace;

[Collection("Headless")]
public sealed class MobileZaloLayoutTests
{
    [Fact]
    public async Task MobileBottomTabBar_StaysOnEverySection_AndRendersContactsFromMeAndTheMeHub()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(),
                    time,
                    startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 390,
                        Height = 844,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Dark,
                    });
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();

                        WorkspaceViewModel? workspace = shell.ActiveWorkspace;
                        Assert.NotNull(workspace);
                        workspace.BackToConversationListCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();

                        Border? desktopRail = view.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "DesktopNavigationRail");
                        Border? bottomTabBar = view.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "MobileBottomTabBar");
                        Assert.NotNull(desktopRail);
                        Assert.NotNull(bottomTabBar);
                        Assert.True(shell.IsCompactLayout);
                        Assert.True(workspace.Navigation.IsCompactLayout);
                        Assert.False(desktopRail.IsVisible);
                        Assert.True(bottomTabBar.IsVisible);

                        await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.PersonalMe).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        Button contacts = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MobileMeContactsButton");
                        contacts.Command!.Execute(contacts.CommandParameter);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(workspace.Navigation.IsContactsSection);
                        Assert.True(workspace.Contacts.Friends.AlphabetIndexLetters.Count > 0);
                        Assert.True(bottomTabBar.IsVisible);

                        await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(workspace.Navigation.IsOmnichannelSection);
                        Assert.False(workspace.Navigation.IsMobileConversationOpen);
                        Assert.True(bottomTabBar.IsVisible);

                        await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.PersonalMe).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(workspace.Navigation.IsPersonalMeSection);
                        Assert.True(bottomTabBar.IsVisible);
                        Control? mobileMePane = view.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "MobileMePaneHost");
                        Assert.NotNull(mobileMePane);
                        Assert.True(mobileMePane.IsVisible);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            default);
    }

    [Fact]
    public async Task MobileSettings_OpensFromMeTab_NavigatesTwoStepDetail_AndReturnsCleanly()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(),
                    time,
                    startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 390,
                        Height = 844,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Dark,
                    });
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();

                        WorkspaceViewModel? workspace = shell.ActiveWorkspace;
                        Assert.NotNull(workspace);
                        await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.PersonalMe).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();

                        shell.OpenMobileSettingsMenuCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(shell.Settings.IsOpen);
                        Assert.True(shell.Settings.IsCompactLayout);
                        Assert.True(shell.Settings.IsMobileCategoryMenuVisible);
                        Assert.False(shell.Settings.IsSettingsDetailPaneVisible);

                        shell.Settings.SelectSectionCommand.Execute(SettingsSection.Storage);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(shell.Settings.IsMobileSectionDetailOpen);
                        Assert.False(shell.Settings.IsMobileCategoryMenuVisible);
                        Assert.True(shell.Settings.IsSettingsDetailPaneVisible);

                        shell.Settings.BackToMobileMenuCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        Assert.False(shell.Settings.IsMobileSectionDetailOpen);
                        Assert.True(shell.Settings.IsMobileCategoryMenuVisible);

                        shell.Settings.CloseCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        Assert.False(shell.Settings.IsOpen);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            default);
    }

    [Fact]
    public async Task MobileChatStack_PushesTimeline_TogglesToolsGrid_PushesFullScreenInfo_AndReopensSameRoom()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(),
                    time,
                    startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 390,
                        Height = 844,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Dark,
                    });
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();

                        WorkspaceViewModel? workspace = shell.ActiveWorkspace;
                        Assert.NotNull(workspace);
                        Assert.True(workspace.ConversationList.Conversations.Count > 0);
                        Guid initialRoomId = workspace.Room.ActiveRoomId;

                        workspace.BackToConversationListCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        Assert.False(workspace.Navigation.IsMobileConversationOpen);
                        Assert.Null(workspace.ConversationList.SelectedConversation);

                        ConversationListItemViewModel firstItem = workspace.ConversationList.Conversations.First(c => c.RoomId == initialRoomId);
                        workspace.ConversationList.SelectedConversation = firstItem;
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(workspace.Navigation.IsMobileConversationOpen);

                        Border? bottomTabBar = view.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "MobileBottomTabBar");
                        Assert.NotNull(bottomTabBar);
                        Assert.False(bottomTabBar.IsVisible);

                        TextBox? composerInput = view.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(tb => tb.Name == "ComposerInput");
                        Assert.NotNull(composerInput);
                        Assert.NotNull(composerInput.FindDescendantOfType<TextPresenter>());

                        workspace.MessageComposer.Panels.ToggleMobileToolsCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(workspace.MessageComposer.Panels.IsMobileToolsPanelVisible);

                        workspace.ToggleDetailsPaneCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(workspace.Navigation.IsMobileDetailsOpen);
                        Control? detailsHost = view.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "DetailsPaneHost");
                        Assert.NotNull(detailsHost);
                        Assert.True(detailsHost.IsVisible);

                        workspace.Room.DetailsDrawer.BackCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        Assert.False(workspace.Navigation.IsMobileDetailsOpen);

                        workspace.BackToConversationListCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        Assert.False(workspace.Navigation.IsMobileConversationOpen);
                        Assert.True(bottomTabBar.IsVisible);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            default);
    }

    [Fact]
    public async Task ConversationTimeline_SmoothWheelScroll_InterpolatesDiscreteNotches()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(),
                    time,
                    startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 1280,
                        Height = 460,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Dark,
                    });
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();

                        WorkspaceViewModel? workspace = shell.ActiveWorkspace;
                        Assert.NotNull(workspace);
                        for (int i = 0; i < 20; i++)
                        {
                            workspace.MessageComposer.ComposerText = $"Smooth scroll line {i}";
                            await workspace.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                        }

                        Dispatcher.UIThread.RunJobs();

                        ListBox? timelineList = view.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(lb => lb.Name == "TimelineListBox");
                        Assert.NotNull(timelineList);

                        ScrollViewer? scrollViewer = timelineList.FindDescendantOfType<ScrollViewer>();
                        Assert.NotNull(scrollViewer);

                        double maxOffset = Math.Max(0.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
                        Assert.True(maxOffset > 100.0);

                        scrollViewer.Offset = new Vector(0, maxOffset);
                        Dispatcher.UIThread.RunJobs();

                        double startY = scrollViewer.Offset.Y;
                        PointerWheelEventArgs wheelUp = new(
                            timelineList,
                            new Pointer(1, PointerType.Mouse, isPrimary: true),
                            timelineList,
                            new Point(100, 100),
                            timestamp: 100,
                            new PointerPointProperties(),
                            KeyModifiers.None,
                            new Vector(0, 1.0))
                        {
                            RoutedEvent = InputElement.PointerWheelChangedEvent,
                        };

                        timelineList.RaiseEvent(wheelUp);
                        Assert.True(wheelUp.Handled);

                        DateTime scrollDeadline = DateTime.UtcNow.AddSeconds(10);
                        while (scrollViewer.Offset.Y >= startY)
                        {
                            if (DateTime.UtcNow >= scrollDeadline)
                            {
                                throw new TimeoutException(
                                    "Wheel-up did not scroll the list: startY=" + startY.ToString(System.Globalization.CultureInfo.InvariantCulture)
                                    + ", offset=" + scrollViewer.Offset.Y.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            }

                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                            Dispatcher.UIThread.RunJobs();
                            await Task.Yield();
                        }

                        double midY = scrollViewer.Offset.Y;
                        Assert.True(midY < startY);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            default);
    }
}
