// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Details.Groups;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace.Layout;

/// <summary>A menu of a phone goes when one of its entries is chosen: nothing is left over what the entry opened.</summary>
[Collection("Headless")]
public sealed class PhoneMenuHeadlessTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ANewGroup_FromThePlusMenu_HasNothingOverIt_AndItsNameTakesATap(bool keepsSoftKeyboardClosed)
        => RunAsync(keepsSoftKeyboardClosed, (vm, view, window) =>
        {
            Button plus = Named<Button>(view, "MobileListPlusButton");
            Tap(window, plus);
            Tap(window, Entry(window, vm.CreateGroupDialog.OpenCommand));

            Assert.True(vm.CreateGroupDialog.IsOpen);
            Assert.False(plus.Flyout!.IsOpen);
            Assert.Empty(Popups(window));

            Control dialog = DialogBehavior.TopOf(view)!;
            TextBox name = dialog.GetVisualDescendants().OfType<TextBox>().First(static box => box.IsEffectivelyVisible);
            // A phone opens a dialog without the keyboard; a computer starts in the name.
            Assert.Equal(!keepsSoftKeyboardClosed, name.IsFocused);
            Tap(window, name);
            Assert.True(name.IsFocused);

            vm.CreateGroupDialog.CloseCommand.Execute(null);
            HeadlessPump.Run(4);
            Assert.True(plus.IsFocused, "the focus did not go back to the button of the menu");
        });

    [Fact]
    public Task ANewDirectChat_FromThePlusMenu_HasNothingOverIt()
        => RunAsync(true, (vm, view, window) =>
        {
            Tap(window, Named<Button>(view, "MobileListPlusButton"));
            Tap(window, Entry(window, vm.NewDirectChatDialog.OpenCommand));

            Assert.True(vm.NewDirectChatDialog.IsOpen);
            Assert.Empty(Popups(window));
        });

    [Fact]
    public Task TheEnterKey_OnAnEntry_ClosesTheMenuToo()
        => RunAsync(false, (vm, view, window) =>
        {
            Button plus = Named<Button>(view, "MobileListPlusButton");
            Tap(window, plus);
            Assert.True(Entry(window, vm.CreateGroupDialog.OpenCommand).Focus(NavigationMethod.Tab));
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            HeadlessPump.Run(4);

            Assert.True(vm.CreateGroupDialog.IsOpen);
            Assert.Empty(Popups(window));
        });

    [Fact]
    public Task AnEntryOfTheMoreMenu_ClosesIt()
        => RunAsync(true, (vm, view, window) =>
        {
            Tap(window, Named<Button>(view, "ConversationMoreButton"));
            Tap(window, Entry(window, vm.ConversationList.ToggleShowHiddenConversationsCommand));

            Assert.True(vm.ConversationList.ShowHiddenConversations);
            Assert.Empty(Popups(window));
        });

    [Theory]
    [InlineData(ContactsSubTab.FriendsList, "friendMore")]
    [InlineData(ContactsSubTab.JoinedGroups, "groupMore")]
    public Task EveryEntryOfAContactMenu_ClosesIt(ContactsSubTab tab, string menu)
        => RunAsync(true, async (vm, view, window) =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            vm.Contacts.ActiveSubTab = tab;
            HeadlessPump.Run(4);

            Button More() => view.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains(menu) && b.IsEffectivelyVisible);
            Button[] Entries() => [.. ((Control)((Flyout)More().Flyout!).Content!).GetLogicalDescendants().OfType<Button>()];

            Tap(window, More());
            int count = Entries().Length;
            Assert.True(count >= 2);
            More().Flyout!.Hide();
            HeadlessPump.Run(4);

            // The last one first: it is what takes a friend or a group away, and it asks before it does.
            for (int i = count - 1; i >= 0; i--)
            {
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                vm.Contacts.ActiveSubTab = tab;
                HeadlessPump.Run(4);
                Button more = More();
                Tap(window, more);
                Button entry = Entries()[i];
                if (!entry.IsEffectivelyVisible)
                {
                    more.Flyout!.Hide();
                    HeadlessPump.Run(4);
                    continue;
                }

                Tap(window, entry);
                Assert.False(more.Flyout!.IsOpen, $"entry {i}: the menu stayed open");
                Assert.Empty(Popups(window));
                for (int back = 0; back < 3 && DialogBehavior.CloseTop(view); back++)
                {
                    HeadlessPump.Run(4);
                }
            }
        });

    [Fact]
    public Task ManagingTheLabels_FromTheMenuOfACustomersRecord_HasNothingOverIt()
        => RunAsync(true, async (vm, view, window) =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            vm.ConversationList.SelectedConversation = vm.ConversationList.Conversations[0];
            HeadlessPump.Run(4);

            // The record's button holds the panel in a flyout: it is opened from a button of its own.
            QuickLabelsPanelView panel = new();
            Flyout flyout = new() { Content = panel };
            Button opener = new() { Width = 44, Height = 44, Flyout = flyout, DataContext = vm };
            window.Content = new Panel { Children = { opener } };
            HeadlessPump.Run(4);
            Tap(window, opener);
            Button manage = Named<Button>(panel, "ManageRoomLabelsButton", logical: true);
            Assert.True(manage.IsEffectivelyVisible);
            Tap(window, manage);

            Assert.True(vm.ConversationList.ActiveLabels.IsDialogOpen);
            Assert.False(flyout.IsOpen);
        });

    [Fact]
    public Task AMembersProfile_FromTheMembersOfAGroup_HasNothingOverIt()
        => RunAsync(true, async (vm, view, window) =>
        {
            vm.ConversationList.SelectedConversation = vm.ConversationList.Conversations.First(static c => c.Kind == ConversationKind.PrivateChannel);
            HeadlessPump.Run(4);
            vm.Room.DetailsDrawer.OpenMembersCommand.Execute(null);
            HeadlessPump.Run(4);

            MembersPaneView members = view.GetVisualDescendants().OfType<MembersPaneView>().Single(static pane => pane.IsEffectivelyVisible);
            Button more = members.GetVisualDescendants().OfType<Button>().First(static b => b.Flyout is Flyout && b.IsEffectivelyVisible);
            Tap(window, more);
            Button profile = Assert.Single(Popups(window)).Child!.GetVisualDescendants().OfType<Button>().First(static b => b.IsEffectivelyVisible);
            Tap(window, profile);

            Assert.True(((AppShellViewModel)view.DataContext!).Profile.IsOpen);
            Assert.False(more.Flyout!.IsOpen);
            Assert.Empty(Popups(window));
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task AMenuThatNoLongerClosesOnAChoice_Stays()
        => RunAsync(true, (vm, view, window) =>
        {
            Button more = Named<Button>(view, "ConversationMoreButton");
            MenuBehavior.SetClosesOnChoice((Control)((Flyout)more.Flyout!).Content!, false);
            Tap(window, more);
            Tap(window, Entry(window, vm.ConversationList.ToggleShowHiddenConversationsCommand));

            Assert.True(more.Flyout!.IsOpen);
        });

    private static T Named<T>(Control root, string name, bool logical = false)
        where T : Control
        => (logical ? root.GetLogicalDescendants().OfType<T>() : root.GetVisualDescendants().OfType<T>()).Single(c => c.Name == name);

    private static Popup[] Popups(Window window)
        =>
        [
            .. window.GetVisualDescendants().OfType<OverlayPopupHost>()
                .Select(static host => (Popup)host.Parent!).Where(static popup => popup.IsOpen),
        ];

    private static Button Entry(Window window, System.Windows.Input.ICommand command)
        => Assert.Single(Popups(window)).Child!.GetVisualDescendants().OfType<Button>().First(b => ReferenceEquals(b.Command, command));

    private static void Tap(Window window, Control control)
    {
        Point middle = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(middle, MouseButton.Left);
        window.MouseUp(middle, MouseButton.Left);
        HeadlessPump.Run(4);
    }

    private static Task RunAsync(bool keepsSoftKeyboardClosed, Action<WorkspaceViewModel, AppShellView, Window> body)
        => RunAsync(keepsSoftKeyboardClosed, (vm, view, window) =>
        {
            body(vm, view, window);
            return Task.CompletedTask;
        });

    private static async Task RunAsync(bool keepsSoftKeyboardClosed, Func<WorkspaceViewModel, AppShellView, Window, Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    shell.SetCompactLayout(true);
                    await shell.AttachSessionAsync(new FakeWorkspaceSession(time)).ConfigureAwait(true);
                    WorkspaceViewModel vm = shell.ActiveWorkspace!;
                    vm.BackToConversationListCommand.Execute(null);
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = 390, Height = 844, Content = view }).Themed();
                    Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                    window.Styles.Add(new StyleInclude(styles) { Source = styles });
                    bool before = DialogBehavior.KeepsSoftKeyboardClosed;
                    DialogBehavior.KeepsSoftKeyboardClosed = keepsSoftKeyboardClosed;
                    window.Show();
                    try
                    {
                        HeadlessPump.Run(4);
                        await body(vm, view, window).ConfigureAwait(true);
                    }
                    finally
                    {
                        DialogBehavior.KeepsSoftKeyboardClosed = before;
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
}
