// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Settings;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "The shell and the fake session are disposed via await using.")]
public sealed class SharingBlockedViewHeadlessTests
{
    [Fact]
    public async Task ConversationTimelineView_ProtectedRoom_HidesShareCopyDownloadAndShowsBanner()
    {
        View blocked = await RenderAsync(blockRoom: true).ConfigureAwait(true);

        Assert.True(blocked.MessageRows > 0);
        Assert.Equal(0, blocked.VisibleShareButtons);
        Assert.Equal(0, blocked.VisibleCopyButtons);
        Assert.Equal(0, blocked.VisibleDownloadButtons);
        Assert.True(blocked.BannerVisible);
        Assert.True(blocked.AllTextBlocksCopyBlocked);
    }

    [Fact]
    public async Task ConversationTimelineView_UnprotectedRoom_ShowsShareAndHidesBanner()
    {
        View open = await RenderAsync(blockRoom: false).ConfigureAwait(true);

        Assert.True(open.VisibleShareButtons > 0);
        Assert.True(open.VisibleCopyButtons > 0);
        Assert.True(open.VisibleDownloadButtons > 0);
        Assert.False(open.BannerVisible);
        Assert.False(open.AllTextBlocksCopyBlocked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharingBlockedSwitch_AfterAFailedSave_ShowsOffAgain(bool timesOut)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            () =>
            {
                TaskCompletionSource<OpStatus> answer = new();
                IRoomManagementWorkspaceSession session = Substitute.For<IRoomManagementWorkspaceSession>();
                _ = session.SetRoomSharingBlockedAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(answer.Task);
                FakeActiveRoomContext context = new() { ActiveRoomId = Guid.CreateVersion7() };
                context.ActiveRoom = new ConversationRoomItem
                {
                    RoomId = context.ActiveRoomId,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "Team",
                };
                RoomSharingBlockedViewModel vm = new(session, new LocalizationService(), context, static () => true, static () => false, static _ => { });

                // The switch of the drawer, bound the way the drawer binds it.
                ToggleSwitch toggle = new() { Command = vm.ToggleCommand };
                _ = toggle.Bind(ToggleSwitch.IsCheckedProperty, new Binding(nameof(vm.IsBlocked)) { Source = vm, Mode = BindingMode.OneWay });
                Window window = HeadlessWindows.Track(new Window { Width = 200, Height = 100, Content = toggle });
                window.Show();
                Dispatcher.UIThread.RunJobs();

                Point centre = toggle.TranslatePoint(new Point(10, toggle.Bounds.Height / 2), window)!.Value;
                window.MouseDown(centre, MouseButton.Left);
                window.MouseUp(centre, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.True(toggle.IsChecked);

                if (timesOut)
                {
                    answer.SetException(new TimeoutException());
                }
                else
                {
                    answer.SetResult(OpStatus.Forbidden);
                }

                Dispatcher.UIThread.RunJobs();

                Assert.False(toggle.IsChecked);
                Assert.True(vm.SaveFailed);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoWaySwitch_WhoseCallFailsAtOnce_ShowsTheSavedValue(bool stranger)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            () =>
            {
                object vm;
                AppShellViewModel? shell = null;
                string property;
                bool saved;
                if (stranger)
                {
                    IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
                    _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot { AllowStrangerMessages = true }));
                    _ = session.Contacts.SetStrangerMessagingPrivacyAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromException<OpStatus>(new ObjectDisposedException("session")));
                    shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
                    _ = shell.AttachSessionAsync(session);
                    Dispatcher.UIThread.RunJobs();
                    (vm, property, saved) = (shell.Settings, nameof(SettingsViewModel.AllowStrangerMessages), true);
                }
                else
                {
                    IWorkspaceSession session = TestSessions.Substitute();
                    _ = session.RoomManagement.UpdateRoomManagementAsync(Arg.Any<Guid>(), Arg.Any<RoomMemberPermissions>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromException<OpStatus>(new ObjectDisposedException("session")));
                    FakeActiveRoomContext context = new() { ActiveRoomId = Guid.CreateVersion7() };
                    context.ActiveRoom = new ConversationRoomItem
                    {
                        RoomId = context.ActiveRoomId,
                        Section = WorkspaceSection.InternalChat,
                        Kind = ConversationKind.PublicChannel,
                        Title = "Team",
                        MemberPermissions = RoomMemberPermissions.SendMessages,
                    };
                    RoomManagementViewModel management = new(session.RoomManagement, context, context.Find, static () => true, static _ => { }, new LocalizationService());
                    management.Load(context.ActiveRoom);
                    (vm, property, saved) = (management, nameof(RoomManagementViewModel.AllowPinMessages), false);
                }

                ToggleSwitch toggle = new();
                _ = toggle.Bind(ToggleSwitch.IsCheckedProperty, new Binding(property) { Source = vm, Mode = BindingMode.TwoWay });
                Window window = HeadlessWindows.Track(new Window { Width = 200, Height = 100, Content = toggle });
                window.Show();
                Dispatcher.UIThread.RunJobs();

                Point centre = toggle.TranslatePoint(new Point(10, toggle.Bounds.Height / 2), window)!.Value;
                window.MouseDown(centre, MouseButton.Left);
                window.MouseUp(centre, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(saved, toggle.IsChecked);
                _ = shell?.DisposeAsync().AsTask();
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private sealed record View(int MessageRows, int VisibleShareButtons, int VisibleCopyButtons, int VisibleDownloadButtons, bool BannerVisible, bool AllTextBlocksCopyBlocked);

    private static async Task<View> RenderAsync(bool blockRoom)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        return await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    FakeWorkspaceSession session = new(time);
                    await using (session.ConfigureAwait(true))
                    {
                        IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);
                        Guid room = rooms.First(static r => r.Section == WorkspaceSection.InternalChat).RoomId;
                        _ = await session.RoomManagement.SetRoomSharingBlockedAsync(room, blockRoom).ConfigureAwait(true);
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                        WorkspaceViewModel vm = shell.ActiveWorkspace!;
                        await vm.SelectRoomAsync(room).ConfigureAwait(true);

                        ConversationTimelineView view = new() { DataContext = vm };
                        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 700, Content = view, RequestedThemeVariant = ThemeVariant.Light });
                        window.Show();
                        Dispatcher.UIThread.RunJobs();

                        // The actions of a message exist once the pointer has been over it.
                        RowPointer.OverEveryRow(window, view);

                        // The Copy action sits in each message's "more" flyout: open every one so its buttons are really in the tree.
                        List<Control> flyoutRoots = [];
                        foreach (Button more in view.GetVisualDescendants().OfType<Button>().Where(static b => b.Flyout is Flyout { Content: Control }).ToList())
                        {
                            Flyout flyout = (Flyout)more.Flyout!;
                            flyout.ShowAt(more);
                            Dispatcher.UIThread.RunJobs();
                            flyoutRoots.Add((Control)flyout.Content!);
                        }

                        List<Button> buttons =
                        [
                            .. view.GetVisualDescendants().OfType<Button>(),
                            .. flyoutRoots.SelectMany(static r => r.GetVisualDescendants().OfType<Button>().Concat(r is Button rb ? [rb] : [])),
                        ];
                        List<RichMessageTextControl> texts = [.. view.GetVisualDescendants().OfType<RichMessageTextControl>()];
                        Border? banner = view.GetVisualDescendants().OfType<Border>().FirstOrDefault(static b => b.Name == "SharingBlockedBanner");
                        return new View(
                            texts.Count + buttons.Count(static b => b.Name == "ShareMessageButton"),
                            buttons.Count(static b => b.Name == "ShareMessageButton" && b.IsEffectivelyVisible),
                            buttons.Count(static b => b.Name == "CopyMessageTextButton" && b.IsEffectivelyVisible),
                            buttons.Count(static b => b.DataContext is MessageEntryViewModel { DownloadAttachmentCommand: { } cmd } && ReferenceEquals(b.Command, cmd) && b.IsEffectivelyVisible),
                            banner?.IsEffectivelyVisible == true,
                            texts.Count > 0 && texts.All(static t => t.IsCopyBlocked));
                    }
                }
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
