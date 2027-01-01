// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Customers;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>The customers section in the whole app: its place in the navigation, Back, and what the device keeps.</summary>
[Collection("Headless")]
public sealed class CustomerSectionShellTests
{
    [Fact]
    public Task TheRail_HasTheSectionAfterTheInbox_WithTheOverdueNumber()
        => RunAsync(1320, (window, view, shell) =>
        {
            Button inbox = view.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible
                && AutomationProperties.GetName(b) == shell.L.RailOmnichannelTooltip);
            Button crm = Named<Button>(view, "RailCustomersButton");

            Assert.True(crm.IsEffectivelyVisible);
            Assert.True(crm.TranslatePoint(default, window)!.Value.Y > inbox.TranslatePoint(default, window)!.Value.Y);
            Assert.Equal(shell.ActiveWorkspace!.CustomerDue.AccessibleName, AutomationProperties.GetName(crm));
            Assert.StartsWith("CRM, ", AutomationProperties.GetName(crm), StringComparison.Ordinal);
            Assert.True(Named<Control>(view, "RailCustomersBadge").IsEffectivelyVisible);

            Press(window, crm);

            Assert.Equal(WorkspaceSection.Crm, shell.ActiveWorkspace.Navigation.ActiveSection);
            Assert.True(view.GetVisualDescendants().OfType<CustomerSectionView>().Single().IsEffectivelyVisible);
            ViewPictures.Save(window, "desktop-section");
        });

    [Theory]
    [InlineData(320)]
    [InlineData(390)]
    [InlineData(560)]
    public Task TheFourTabs_FitTheBar_AndTheSectionStandsBetweenSupportAndMe(int width)
        => RunAsync(width, (window, view, shell) =>
        {
            Border bar = Named<Border>(view, "MobileBottomTabBar");
            Button[] tabs = [.. bar.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible)];

            Assert.Equal(
                ["MobileTabMessagesButton", "MobileTabSupportButton", "MobileTabCustomersButton", "MobileTabMeButton"],
                tabs.Select(static b => b.Name));
            Assert.All(tabs, tab =>
            {
                double left = tab.TranslatePoint(default, window)!.Value.X;
                Assert.True(left >= 0 && left + tab.Bounds.Width <= width + 0.5, $"{tab.Name} at {left}, {tab.Bounds.Width} wide");
                Assert.True(tab.Bounds is { Width: >= 44, Height: >= 44 }, $"{tab.Name} is {tab.Bounds.Size}");
                TextBlock label = tab.GetVisualDescendants().OfType<TextBlock>().First(static t => t.IsEffectivelyVisible);
                Assert.True(label.DesiredSize.Width <= tab.Bounds.Width, $"{label.Text} needs {label.DesiredSize.Width}");
            });
            Assert.True(Named<Control>(view, "MobileTabCustomersBadge").IsEffectivelyVisible);
        });

    [Theory]
    [InlineData(400)]
    [InlineData(1320)]
    public Task Back_AndAltLeft_CloseTheRecordFirst_AndThenLeaveTheSection(int width)
        => RunAsync(width, (window, view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
            vm.Customers.ShowListCommand.Execute(null);
            HeadlessPump.Run(4);

            foreach (bool byKey in (bool[])[false, true])
            {
                vm.Customers.OpenCommand.Execute(vm.Customers.Rows[0]);
                HeadlessPump.Run(4);
                Assert.True(vm.Customers.Record.IsOpen);

                Assert.True(Back(window, byKey));

                Assert.False(vm.Customers.Record.IsOpen);
                Assert.Equal(WorkspaceSection.Crm, vm.Navigation.ActiveSection);
            }

            Assert.True(Back(window, byKey: false));
            Assert.Equal(WorkspaceSection.InternalChat, vm.Navigation.ActiveSection);
        });

    [Fact]
    public Task TheViewChosen_IsKeptForTheAccount_UntilItSignsOut()
        => RunAsync(1320, async (window, view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            string scope = vm.Account.ScopeKey;
            vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);

            vm.Customers.ShowListCommand.Execute(null);

            Assert.False(shell.Settings.ToPreferences().CustomerBoardChoices[scope]);

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.DoesNotContain(scope, shell.Settings.ToPreferences().CustomerBoardChoices.Keys);
        });

    [Fact]
    public Task ThePipelineChosen_IsKeptForTheAccount_UntilItSignsOut()
        => RunAsync(1320, async (window, view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            string scope = vm.Account.ScopeKey;
            vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
            HeadlessPump.Run(4);

            vm.Customers.ChoosePipelineCommand.Execute(vm.Customers.Chooser.Choices.Last(static c => c.PipelineId != Guid.Empty));

            Assert.True(shell.Settings.ToPreferences().CustomerPipelineChoices.ContainsKey(scope));

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.DoesNotContain(scope, shell.Settings.ToPreferences().CustomerPipelineChoices.Keys);
            Assert.DoesNotContain(scope, shell.Settings.ToPreferences().CustomerListOnePipelineChoices.Keys);
        });

    [Fact]
    public Task TheListOfAllCustomers_IsKeptForTheAccount_UntilItSignsOut()
        => RunAsync(1320, async (window, view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            string scope = vm.Account.ScopeKey;
            vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);

            vm.Customers.ShowBookCommand.Execute(null);

            Assert.True(shell.Settings.ToPreferences().CustomerBookChoices[scope]);
            Assert.DoesNotContain(scope, shell.Settings.ToPreferences().CustomerBoardChoices.Keys);

            vm.Customers.ShowBoardCommand.Execute(null);

            Assert.DoesNotContain(scope, shell.Settings.ToPreferences().CustomerBookChoices.Keys);
            vm.Customers.ShowBookCommand.Execute(null);

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.DoesNotContain(scope, shell.Settings.ToPreferences().CustomerBookChoices.Keys);
            Assert.Empty(vm.CustomerBook.Rows);
        });

    [Fact]
    public Task TheAppLock_EmptiesTheBook_AndUnlockingReadsItAgain()
        => RunAsync(1320, (window, view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
            vm.Customers.ShowBookCommand.Execute(null);
            HeadlessPump.Run(4);
            Assert.Equal(30, vm.CustomerBook.Rows.Count);
            vm.CustomerBook.OpenCommand.Execute(vm.CustomerBook.Rows.First(static r => r.Name == "Anh Minh Đức"));
            HeadlessPump.Run(4);
            Assert.NotEmpty(vm.RecordDetails.Phone);

            shell.IsWorkspaceLocked = true;
            HeadlessPump.Run(4);

            Assert.Empty(vm.CustomerBook.Rows);
            Assert.Empty(vm.RecordDetails.Phone);

            shell.IsWorkspaceLocked = false;
            HeadlessPump.Run(4);

            Assert.Equal(30, vm.CustomerBook.Rows.Count);
            Assert.NotEmpty(vm.RecordDetails.Phone);

            // Back closes the record of a customer picked from the list of all, and then leaves the section.
            Assert.True(Back(window, byKey: false));
            Assert.False(vm.Customers.Record.IsOpen);
            Assert.True(vm.Customers.IsBook);
        });

    [Fact]
    public Task TheRecord_NamesTheTagsTheCustomerHas()
        => RunAsync(1320, (window, view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
            vm.Customers.ShowListCommand.Execute(null);
            vm.Customers.OpenCommand.Execute(vm.Customers.Rows.First(static r => r.Name.StartsWith("Chị Lan", StringComparison.Ordinal)));
            HeadlessPump.Run(4);

            string[] held = [.. vm.Room.QuickLabels.Items.Where(static i => i.IsAssigned).Select(static i => i.Name)];
            Assert.NotEmpty(held);
            Assert.NotEqual(vm.Room.QuickLabels.Items.Count, held.Length);
            Assert.Equal(held, Named<ItemsControl>(view, "CustomerRecordTags").GetVisualDescendants().OfType<TextBlock>()
                .Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text));
        });

    [Theory]
    [InlineData(WorkspaceSection.Crm, true)]
    [InlineData(WorkspaceSection.Omnichannel, true)]
    [InlineData(WorkspaceSection.InternalChat, false)]
    public Task ManageLabels_OpensTheLabelsOfTheOpenConversation(WorkspaceSection section, bool ofCustomers)
        => RunAsync(1320, (window, view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            vm.SwitchSectionCommand.Execute(section);
            HeadlessPump.Run(4);
            if (section == WorkspaceSection.Crm)
            {
                vm.Customers.ShowListCommand.Execute(null);
                vm.Customers.OpenCommand.Execute(vm.Customers.Rows.First(static r => r.Name.StartsWith("Chị Lan", StringComparison.Ordinal)));
                HeadlessPump.Run(4);
            }

            QuickLabelsPanelView panel = new() { DataContext = vm };
            Window host = HeadlessWindows.Track(new Window { Width = 300, Height = 500, Content = panel });
            host.Show();
            HeadlessPump.Run(4);

            Press(host, Named<Button>(panel, "ManageRoomLabelsButton"));

            ConversationLabelManagerViewModel opened = ofCustomers ? vm.ConversationList.OmnichannelLabels : vm.ConversationList.Labels;
            Assert.True(opened.IsDialogOpen);
            Assert.True(view.GetVisualDescendants().OfType<ManageLabelsDialogView>()
                .Single(static m => m.IsEffectivelyVisible).DataContext == opened);
            host.Close();
        });

    [Fact]
    public Task ManageLabels_IsOfferedOnlyToWhoMayManageTheTags()
        => RunAsync(1320, (window, _, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            vm.SwitchSectionCommand.Execute(WorkspaceSection.Omnichannel);
            HeadlessPump.Run(4);
            QuickLabelsPanelView panel = new() { DataContext = vm };
            Window host = HeadlessWindows.Track(new Window { Width = 300, Height = 500, Content = panel });
            host.Show();
            HeadlessPump.Run(4);
            Assert.True(Named<Button>(panel, "ManageRoomLabelsButton").IsVisible);

            vm.ConversationList.OmnichannelLabels.CanManage = false;
            HeadlessPump.Run(4);

            Assert.False(Named<Button>(panel, "ManageRoomLabelsButton").IsVisible);
            Assert.False(Named<Border>(panel, "ManageRoomLabelsLine").IsVisible);
            host.Close();
        });

    [Theory]
    [InlineData(390)]
    [InlineData(1320)]
    public Task TheRecord_NamesTheCustomerInFull(int width)
        => RunAsync(width, (_, view, shell) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            OpenRecordOfLan(vm);

            TextBlock name = Named<TextBlock>(view, "CustomerRecordFullName");
            Assert.True(name.IsEffectivelyVisible);
            Assert.Equal("Chị Lan Anh (Công ty Minh Tâm)", name.Text);
            Assert.Equal(TextWrapping.Wrap, name.TextWrapping);
        });

    [Fact]
    public Task OnAPhone_TheScrollBarOfTheRecord_StaysAtTheEdge()
        => RunAsync(390, (_, view, shell) =>
        {
            OpenRecordOfLan(shell.ActiveWorkspace!);

            ScrollViewer scroll = Named<ScrollViewer>(view, "CustomerRecordScroll");
            ScrollBar bar = scroll.GetVisualDescendants().OfType<ScrollBar>()
                .First(b => b.Orientation == Orientation.Vertical && ReferenceEquals(b.TemplatedParent, scroll));
            Assert.All(bar.GetVisualDescendants().OfType<RepeatButton>(), static b => Assert.True(b.MinWidth < 44, $"{b.Name}: {b.MinWidth}"));
        });

    private static void OpenRecordOfLan(WorkspaceViewModel vm)
    {
        vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
        HeadlessPump.Run(4);
        vm.Customers.ShowListCommand.Execute(null);
        vm.Customers.OpenCommand.Execute(vm.Customers.Rows.First(static r => r.Name.StartsWith("Chị Lan", StringComparison.Ordinal)));
        HeadlessPump.Run(4);
    }

    [Fact]
    public Task CtrlV_AttachesNothingInTheSection()
    {
        FakeClipboardService clipboard = new();
        clipboard.ClipboardMediaFiles.Add(new() { FileName = "a.png", ContentType = "image/png", Data = [1, 2, 3] });
        return RunAsync(
            1320,
            async (window, view, shell) =>
            {
                WorkspaceViewModel vm = shell.ActiveWorkspace!;
                vm.SwitchSectionCommand.Execute(WorkspaceSection.Crm);
                HeadlessPump.Run(4);
                _ = Named<Button>(view, "BoardViewButton").Focus();

                window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
                await Task.Yield();
                HeadlessPump.Run(4);

                Assert.False(vm.MessageComposer.Attachments.HasPendingAttachment);
            },
            clipboard);
    }

    private static T Named<T>(Control root, string name)
        where T : Control
        => root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static void Press(Window window, Button button)
    {
        _ = button.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        HeadlessPump.Run(4);
    }

    private static bool Back(Window window, bool byKey)
    {
        if (byKey)
        {
            window.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
            HeadlessPump.Run(4);
            return true;
        }

        Avalonia.Interactivity.RoutedEventArgs e = new(TopLevel.BackRequestedEvent);
        window.RaiseEvent(e);
        HeadlessPump.Run(4);
        return e.Handled;
    }

    private static Task RunAsync(int width, Action<Window, AppShellView, AppShellViewModel> body)
        => RunAsync(width, (window, view, shell) =>
        {
            body(window, view, shell);
            return Task.CompletedTask;
        });

    private static async Task RunAsync(int width, Func<Window, AppShellView, AppShellViewModel, Task> body, FakeClipboardService? clipboard = null)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 3, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, clipboardService: clipboard);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 840, Content = view });
                    window.Show();
                    try
                    {
                        HeadlessPump.Run(4);
                        if (width < 700)
                        {
                            shell.ActiveWorkspace!.BackToConversationListCommand.Execute(null);
                            HeadlessPump.Run(4);
                        }

                        await body(window, view, shell).ConfigureAwait(true);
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
