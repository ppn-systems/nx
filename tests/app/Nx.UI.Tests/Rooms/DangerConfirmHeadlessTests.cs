// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>The confirmation on screen, opened by a click on the real buttons of the shell, on a desktop and on a phone.</summary>
[Collection("Headless")]
public sealed class DangerConfirmHeadlessTests
{
    private const string LongName = "Nhóm phụ huynh và giáo viên chủ nhiệm khối mười hai năm học hai nghìn hai mươi sáu cơ sở Nguyễn Thị Minh Khai";

    /// <summary>The buttons of the details that ask.</summary>
    public enum Ask
    {
        Clear,
        Leave,
        Dissolve,
    }

    [Theory]
    [InlineData(1320, 840)]
    [InlineData(390, 844)]
    [InlineData(390, 480)]
    public Task EachButtonOfTheDetails_OpensTheDialog_WholeOnScreen_WithCancelFocused(int width, int height)
        => RunAsync(width, height, async scene =>
        {
            await scene.OpenDetailsOfAGroupAsync().ConfigureAwait(true);
            foreach (Ask ask in Enum.GetValues<Ask>())
            {
                scene.Click(scene.DetailsButton(scene.Command(ask)));

                Assert.True(scene.Question.IsOpen, $"{ask}: nothing was asked");
                Assert.Contains(LongName, scene.Question.Message, StringComparison.Ordinal);
                Assert.Same(scene.Named<Button>("DangerCancel"), scene.Focused);
                scene.AssertWholeOnScreen(ask);

                // Enter presses what holds the focus, and that is Cancel.
                scene.Press(Key.Enter, PhysicalKey.Enter);
                Assert.False(scene.Question.IsOpen, $"{ask}: Enter did not cancel");
                Assert.Contains(scene.Vm.ConversationList.Conversations, c => c.RoomId == scene.RoomId);
            }
        });

    [Theory]
    [InlineData(1320, 840)]
    [InlineData(390, 480)]
    public Task TheClearDialog_ChoosesWhoLoses_WithItsOwnButtons(int width, int height)
        => RunAsync(width, height, async scene =>
        {
            await scene.OpenDetailsOfAGroupAsync().ConfigureAwait(true);
            scene.Click(scene.DetailsButton(scene.Command(Ask.Clear)));
            RadioButton onlyMe = scene.Named<RadioButton>("DangerOnlyMe");
            RadioButton everyone = scene.Named<RadioButton>("DangerEveryone");
            Assert.True(onlyMe.IsChecked);

            everyone.BringIntoView();
            Pump();
            scene.Click(everyone);

            Assert.True(scene.Question.ForEveryone);
            Assert.False(scene.Named<Button>("DangerConfirm").IsEffectivelyEnabled);
            Assert.True(scene.Named<CheckBox>("DangerAcknowledge").IsEffectivelyVisible);
            scene.AssertWholeOnScreen(Ask.Clear);
            onlyMe.BringIntoView();
            Pump();
            scene.Click(onlyMe);
            Assert.False(scene.Question.ForEveryone);
            Assert.True(scene.Named<Button>("DangerConfirm").IsEffectivelyEnabled);
        });

    [Theory]
    [InlineData(1320, 840)]
    [InlineData(390, 480)]
    public Task TheLongestDialog_WithItsRefusal_StaysWholeOnScreen_AndItsButtonsCanBePressed(int width, int height)
        => RunAsync(width, height, async scene =>
        {
            await scene.OpenDetailsOfAGroupAsync().ConfigureAwait(true);
            scene.Click(scene.DetailsButton(scene.Command(Ask.Dissolve)));
            Button confirm = scene.Named<Button>("DangerConfirm");
            Assert.False(confirm.IsEffectivelyEnabled);

            CheckBox tick = scene.Named<CheckBox>("DangerAcknowledge");
            tick.BringIntoView();
            Pump();
            scene.Click(tick);
            Assert.True(scene.Question.IsAcknowledged);
            Assert.True(confirm.IsEffectivelyEnabled);

            // The room is gone on the server: the dissolve is refused.
            _ = await scene.Vm.Session.RoomManagement.DeleteRoomAsync(scene.RoomId).ConfigureAwait(true);
            scene.Click(confirm);

            Assert.True(scene.Question.IsOpen);
            Assert.Equal(scene.Vm.L.ActionFailedNotice, scene.Named<TextBlock>("DangerRefusal").Text);
            Assert.True(scene.Named<TextBlock>("DangerRefusal").IsEffectivelyVisible);
            scene.AssertWholeOnScreen(Ask.Dissolve);

            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(scene.Question.IsOpen);
        });

    [Theory]
    [InlineData(1320)]
    [InlineData(390)]
    public Task TheGroupList_LeaveAsks_AndTheMenuGoesAway(int width)
        => RunAsync(width, 840, scene =>
        {
            _ = scene.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts);
            scene.Vm.Contacts.ActiveSubTab = ContactsSubTab.JoinedGroups;
            Pump();
            JoinedGroupContactItemViewModel group = scene.Vm.Contacts.Groups.JoinedGroups.First(g => g.CanLeave);
            Button more = scene.View.GetVisualDescendants().OfType<Button>()
                .First(b => b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, group) && b.Flyout is not null);
            scene.Click(more);
            Button leave = scene.Window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, group.LeaveGroupCommand));

            scene.Click(leave);

            Assert.True(scene.Question.IsOpen);
            Assert.Contains(group.Title, scene.Question.Message, StringComparison.Ordinal);
            Assert.False(more.Flyout!.IsOpen);
            Assert.Same(scene.Named<Button>("DangerCancel"), scene.Focused);
            scene.AssertWholeOnScreen(Ask.Leave);

            // A click beside the card cancels.
            scene.ClickAt(new Point(4, 4));
            Assert.False(scene.Question.IsOpen);
            return Task.CompletedTask;
        });

    [Fact]
    public Task Dissolve_IsInBothPanes_ForTheOwner_AndInNeither_ForAMember()
        => RunAsync(1320, 840, async scene =>
        {
            await scene.OpenDetailsOfAGroupAsync().ConfigureAwait(true);
            foreach (DetailsSubPane pane in new[] { DetailsSubPane.Overview, DetailsSubPane.ManageGroup })
            {
                scene.Vm.Room.DetailsDrawer.SubPane = pane;
                Pump();
                scene.Click(scene.DetailsButton(scene.Command(Ask.Dissolve)));
                Assert.True(scene.Question.NeedsAcknowledgement, $"{pane}: not the dissolve question");
                scene.Press(Key.Escape, PhysicalKey.Escape);
            }

            // A public group joined from the browser: the member holds no more than the member's role in it.
            Guid open = (await scene.Vm.Session.RoomDirectory.ListPublicChannelsAsync(string.Empty, Guid.Empty).ConfigureAwait(true))
                .Channels.First(c => !c.IsJoined).RoomId;
            _ = await scene.Vm.Session.RoomDirectory.JoinPublicChannelAsync(open).ConfigureAwait(true);
            await scene.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
            await scene.Vm.SelectRoomAsync(open).ConfigureAwait(true);
            foreach (DetailsSubPane pane in new[] { DetailsSubPane.Overview, DetailsSubPane.ManageGroup })
            {
                scene.Vm.Room.DetailsDrawer.SubPane = pane;
                Pump();
                Assert.DoesNotContain(
                    scene.View.GetVisualDescendants().OfType<Button>(),
                    b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, scene.Command(Ask.Dissolve)));
            }
        });

    // The fake has no room of a unit, so the two real views are shown over a session that serves one.
    [Fact]
    public async Task TheRoomOfAUnit_ShowsNoLeaveButton_InTheDetailsAndTheGroupList()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                ConversationRoomItem[] rooms =
                [
                    Group("Lớp 12A", OrganizationUnitKind.Class),
                    Group("Nhóm tự lập", OrganizationUnitKind.None),
                ];
                IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
                _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
                _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
                WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });
                await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
                await vm.InitializeAsync().ConfigureAwait(true);
                vm.Contacts.ActiveSubTab = ContactsSubTab.JoinedGroups;
                DangerActionsView details = new() { DataContext = vm };
                GroupsTabView list = new() { DataContext = vm };
                StackPanel panel = new() { Children = { details, list } };
                list.Height = 600;
                Window window = HeadlessWindows.Track(new Window { Width = 390, Height = 844, Content = panel });
                window.Show();
                try
                {
                    foreach (ConversationRoomItem room in rooms)
                    {
                        bool mayLeave = room.ManagedUnitKind == OrganizationUnitKind.None;
                        await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
                        Pump();
                        Button leave = details.GetVisualDescendants().OfType<Button>()
                            .Single(b => ReferenceEquals(b.Command, vm.Room.RoomActions.LeaveCommand));
                        Assert.Equal(mayLeave, leave.IsEffectivelyVisible);

                        JoinedGroupContactItemViewModel group = vm.Contacts.Groups.JoinedGroups.Single(g => g.RoomId == room.RoomId);
                        Button more = list.GetVisualDescendants().OfType<Button>()
                            .First(b => b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, group) && b.Flyout is not null);
                        more.Flyout!.ShowAt(more);
                        Pump();
                        Button inMenu = window.GetVisualDescendants().OfType<Button>()
                            .Single(b => ReferenceEquals(b.DataContext, group) && ReferenceEquals(b.Command, group.LeaveGroupCommand));
                        Assert.Equal(mayLeave, inMenu.IsEffectivelyVisible);
                        more.Flyout.Hide();
                        Pump();
                    }
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static ConversationRoomItem Group(string title, OrganizationUnitKind unit) => new()
    {
        RoomId = Guid.CreateVersion7(),
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PrivateChannel,
        Title = title,
        MyRole = RoomMemberRole.Member,
        ManagedUnitKind = unit,
    };

    private static void Pump()
    {
        for (int i = 0; i < 8; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(int width, int height, Func<Scene, Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 25, 3, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view });
                    window.Show();
                    try
                    {
                        Scene scene = new(window, view, shell);
                        Pump();
                        await body(scene).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed class Scene(Window window, AppShellView view, AppShellViewModel shell)
    {
        public Window Window => window;

        public AppShellView View => view;

        public WorkspaceViewModel Vm => shell.ActiveWorkspace!;

        public DangerConfirmViewModel Question => this.Vm.Room.RoomActions.Confirmation;

        public Guid RoomId { get; private set; }

        public IInputElement? Focused => window.FocusManager?.GetFocusedElement();

        public ICommand Command(Ask ask) => ask switch
        {
            Ask.Clear => this.Vm.Room.RoomActions.ClearHistoryCommand,
            Ask.Leave => this.Vm.Room.RoomActions.LeaveCommand,
            Ask.Dissolve or _ => this.Vm.Room.RoomActions.DeleteCommand,
        };

        // A group the member owns, under a long name, with the details open.
        public async Task OpenDetailsOfAGroupAsync()
        {
            ConversationRoomItem room = (await this.Vm.Session.LoadRoomsAsync().ConfigureAwait(true)).First(r =>
                r.Section == WorkspaceSection.InternalChat
                && r.Kind != ConversationKind.Direct
                && r.MyRole == RoomMemberRole.Owner
                && r.ManagedUnitKind == OrganizationUnitKind.None);
            this.RoomId = room.RoomId;
            _ = await this.Vm.Session.RoomManagement.UpdateRoomProfileAsync(room.RoomId, LongName, room.Topic, Guid.Empty).ConfigureAwait(true);
            await this.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
            await this.Vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
            Pump();
            // A wide window shows the details already; a phone opens them over the conversation.
            if (this.Vm.Navigation.IsCompactLayout || !this.Vm.Navigation.IsDetailsPaneOpen)
            {
                this.Vm.ToggleDetailsPaneCommand.Execute(null);
            }

            Pump();
        }

        public Button DetailsButton(ICommand command)
        {
            Button button = view.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, command));
            button.BringIntoView();
            Pump();
            return button;
        }

        public T Named<T>(string name)
            where T : Control
            => view.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

        public void Click(Control target) => this.ClickAt(this.Center(target));

        public void ClickAt(Point at)
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Pump();
        }

        public void Press(Key key, PhysicalKey physical)
        {
            window.KeyPress(key, RawInputModifiers.None, physical, null);
            window.KeyRelease(key, RawInputModifiers.None, physical, null);
            Pump();
        }

        // Every part of the card is inside the window, and nothing of its text is cut off sideways.
        public void AssertWholeOnScreen(Ask ask)
        {
            Rect screen = new(window.ClientSize);
            foreach (string name in new[] { "DangerTitle", "DangerBody", "DangerCancel", "DangerConfirm" })
            {
                Control part = this.Named<Control>(name);
                Rect bounds = new(part.TranslatePoint(default, window)!.Value, part.Bounds.Size);
                Assert.True(screen.Contains(bounds), $"{ask}: {name} at {bounds} is outside {screen}");
                Assert.True(bounds.Width > 0 && bounds.Height > 0, $"{ask}: {name} has no size");
            }

            TextBlock message = this.Named<TextBlock>("DangerMessage");
            ScrollViewer body = this.Named<ScrollViewer>("DangerBody");
            Assert.True(message.Bounds.Width <= body.Viewport.Width, $"{ask}: the message is wider than the dialog");
        }

        private Point Center(Control target)
            => target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
    }
}
