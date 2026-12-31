// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Headless view tests for the compact Contacts sub-tab bar and its scoped search box.</summary>
[Collection("Headless")]
public sealed class ContactsCompactTabBarTests
{
    private static readonly string[] s_tabNames =
    [
        "MobileContactsTabFriends",
        "MobileContactsTabGroups",
        "MobileContactsTabRequests",
        "MobileContactsTabInvites",
    ];

    [Theory]
    [InlineData(AppLocale.Vietnamese, 12, "12")]
    [InlineData(AppLocale.English, 12, "12")]
    [InlineData(AppLocale.Vietnamese, 120, "99+")]
    [InlineData(AppLocale.English, 120, "99+")]
    public async Task CompactContacts_At360_AllFourTabsAreFullyVisible_WithoutHorizontalScroll(AppLocale locale, int pending, string badge)
    {
        await RunAsync(locale, (vm, view, window) =>
        {
            vm.Contacts.Requests.IncomingRequestsCount = pending;
            vm.Contacts.Requests.GroupInvitationsCount = pending;
            Settle();

            Button[] tabs = [.. s_tabNames.Select(n => Find<Button>(view, n))];
            Assert.All(tabs, tab =>
            {
                Assert.True(tab.IsEffectivelyVisible);
                Assert.Equal(tabs[0].Bounds.Width, tab.Bounds.Width, 1.0);
                Assert.True(tab.Bounds.Height >= 44);
                Assert.DoesNotContain(tab.GetVisualAncestors(), a => a is ScrollViewer);
                AssertInside(tab, window);

                TextBlock label = tab.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("contacts-tab-label"));
                Assert.DoesNotContain(label.TextLayout.TextLines, line => line.HasCollapsed);
                AssertInside(label, tab);
            });

            foreach (Button tab in tabs[2..])
            {
                Border pill = tab.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("contacts-tab-badge"));
                Assert.True(pill.IsVisible);
                Assert.Equal(badge, pill.GetVisualDescendants().OfType<TextBlock>().Single().Text);
                AssertInside(pill, tab);
            }

            Assert.Equal(vm.L.Format("ContactsTabPendingFormat", vm.L.ContactsNavFriendRequests, pending), AutomationProperties.GetName(tabs[2]));
            Assert.Equal(vm.L.Format("ContactsTabPendingFormat", vm.L.ContactsNavGroupInvitations, pending), AutomationProperties.GetName(tabs[3]));
            Assert.Equal(vm.L.ContactsNavGroups, AutomationProperties.GetName(tabs[1]));
            Assert.Equal(vm.L.ContactsNavGroups, ToolTip.GetTip(tabs[1]));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task CompactContacts_SelectingATab_MovesTheActiveState()
    {
        await RunAsync(AppLocale.Vietnamese, (vm, view, window) =>
        {
            Button[] tabs = [.. s_tabNames.Select(n => Find<Button>(view, n))];
            ContactsSubTab[] values = [ContactsSubTab.FriendsList, ContactsSubTab.JoinedGroups, ContactsSubTab.FriendRequests, ContactsSubTab.GroupInvitations];

            // Backwards, so that every step moves away from the tab that is already active.
            for (int i = tabs.Length - 1; i >= 0; i--)
            {
                Point center = tabs[i].TranslatePoint(new Point(tabs[i].Bounds.Width / 2, tabs[i].Bounds.Height - 4), window)!.Value;
                window.MouseDown(center, Avalonia.Input.MouseButton.Left);
                window.MouseUp(center, Avalonia.Input.MouseButton.Left);
                Settle();

                Assert.Equal(values[i], vm.Contacts.ActiveSubTab);
                Assert.Same(tabs[i], Assert.Single(tabs, t => t.Classes.Contains("active")));
            }
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task CompactContacts_GroupsTab_HeaderSearchFiltersGroups()
    {
        await RunAsync(AppLocale.Vietnamese, (vm, view, window) =>
        {
            vm.Contacts.ActiveSubTab = ContactsSubTab.JoinedGroups;
            Settle();
            int total = vm.Contacts.Groups.JoinedGroups.Count;
            string title = vm.Contacts.Groups.JoinedGroups[0].Title;

            TextBox search = Assert.Single(view.GetVisualDescendants().OfType<TextBox>(), t => t.IsEffectivelyVisible);
            Assert.Equal("MobileContactsGroupsSearch", search.Name);
            search.Text = title;
            Settle();

            Assert.True(total > 1);
            Assert.Equal(title, Assert.Single(vm.Contacts.Groups.JoinedGroups).Title);
            Assert.Equal(string.Empty, vm.Contacts.Friends.FriendsSearchQuery);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task CompactContacts_InvitationTabs_HideSearch()
    {
        await RunAsync(AppLocale.Vietnamese, (vm, view, window) =>
        {
            Control searchBox = Find<Control>(view, "MobileContactsSearchBox");
            Button addFriend = view.GetVisualDescendants().OfType<Button>().Single(
                b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == vm.L.NewDirectChatTooltip);
            Button firstTab = Find<Button>(view, s_tabNames[0]);
            Point buttonAt = addFriend.TranslatePoint(default, window)!.Value;
            Point tabsAt = firstTab.TranslatePoint(default, window)!.Value;
            Assert.True(searchBox.IsEffectivelyVisible);

            foreach (ContactsSubTab tab in new[] { ContactsSubTab.FriendRequests, ContactsSubTab.GroupInvitations })
            {
                vm.Contacts.ActiveSubTab = tab;
                Settle();

                Assert.False(searchBox.IsEffectivelyVisible);
                Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBox>(), t => t.IsEffectivelyVisible);
                Assert.Equal(buttonAt, addFriend.TranslatePoint(default, window)!.Value);
                Assert.Equal(tabsAt, firstTab.TranslatePoint(default, window)!.Value);
            }
        }).ConfigureAwait(true);
    }

    private static T Find<T>(ContactsView view, string name)
        where T : Control
        => view.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void AssertInside(Control inner, Visual outer)
    {
        Point origin = inner.TranslatePoint(default, outer)!.Value;
        Assert.True(inner.Bounds.Width > 0);
        Assert.InRange(origin.X, -0.5, outer.Bounds.Width);
        Assert.InRange(origin.X + inner.Bounds.Width, 0, outer.Bounds.Width + 0.5);
    }

    private static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
    }

    private static async Task RunAsync(AppLocale locale, Action<WorkspaceViewModel, ContactsView, Window> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
                AppShellView shellView = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    shellView.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 360,
                        Height = 640,
                        Content = shellView,
                        FontFamily = new Avalonia.Media.FontFamily("avares://Avalonia.Fonts.Inter/Assets#Inter"),
                    });
                    window.Show();
                    try
                    {
                        Settle();
                        WorkspaceViewModel vm = shell.ActiveWorkspace!;
                        vm.L.Locale = locale;
                        vm.BackToConversationListCommand.Execute(null);
                        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
                        Settle();

                        body(vm, Assert.Single(shellView.GetVisualDescendants().OfType<ContactsView>()), window);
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
}
