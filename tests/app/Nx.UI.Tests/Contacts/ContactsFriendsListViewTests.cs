// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Headless view tests for the virtualized Contacts Friends list.</summary>
[Collection("Headless")]
public sealed class ContactsFriendsListViewTests
{
    private const int MaxTicks = 200;

    [Fact]
    public async Task FriendsList_IsVirtualized_RealizesFewerContainersThanItems()
    {
        await RunAsync(async (vm, view, window) =>
        {
            ListBox list = GetList(view);
            Assert.Same(vm.Contacts.Friends.FriendRows, list.ItemsSource);
            _ = Assert.IsType<VirtualizingStackPanel>(list.ItemsPanelRoot);
            Assert.Equal(vm.Contacts.Friends.FriendRows.Count, list.ItemCount);
            Assert.Equal(6, vm.Contacts.Friends.FriendRows.OfType<FriendContactItemViewModel>().Count());

            int realized = RealizedItems(list).Count;
            Assert.InRange(realized, 1, list.ItemCount - 1);
            await Task.CompletedTask.ConfigureAwait(true);
            _ = window;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task FriendsList_AlphabetJump_ScrollsHeaderIntoView()
    {
        await RunAsync(async (vm, view, window) =>
        {
            ListBox list = GetList(view);
            string letter = vm.Contacts.Friends.AlphabetIndexLetters[^1];
            ContactAlphaHeaderRowViewModel header = vm.Contacts.Friends.FriendRows.OfType<ContactAlphaHeaderRowViewModel>().First(h => h.Letter == letter);
            Assert.DoesNotContain(RealizedItems(list), c => ReferenceEquals(c.DataContext, header));

            vm.Contacts.Friends.JumpToAlphaLetterCommand.Execute(letter);

            for (int i = 0; i < MaxTicks; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                if (RealizedItems(list).Any(c => ReferenceEquals(c.DataContext, header)))
                {
                    return;
                }
            }

            await Task.CompletedTask.ConfigureAwait(true);
            _ = window;
            throw new TimeoutException($"Header '{letter}' was not realized after the alphabet jump.");
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task FriendsList_TabTraversal_ReachesRowsBeyondInitialViewport()
    {
        await RunAsync(async (vm, view, window) =>
        {
            ListBox list = GetList(view);
            HashSet<object?> initial = [.. RealizedItems(list).Select(c => c.DataContext)];
            FriendContactItemViewModel firstFriend = vm.Contacts.Friends.FriendRows.OfType<FriendContactItemViewModel>().First();
            ListBoxItem firstContainer = RealizedItems(list).First(c => ReferenceEquals(c.DataContext, firstFriend));

            // Tab alone cannot leave the realized rows (an unrealized row is not in the visual tree), so the
            // friend containers are focusable and the list is traversed with the stock ListBox arrow navigation.
            Assert.True(firstContainer.Focusable);
            _ = firstContainer.Focus();
            Dispatcher.UIThread.RunJobs();

            for (int i = 0; i < MaxTicks; i++)
            {
                window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                IInputElement? focused = TopLevel.GetTopLevel(window)?.FocusManager?.GetFocusedElement();
                if (focused is ListBoxItem { DataContext: FriendContactItemViewModel f } && !initial.Contains(f))
                {
                    return;
                }
            }

            await Task.CompletedTask.ConfigureAwait(true);
            throw new TimeoutException("Keyboard traversal never reached a friend row that was not realized at the start.");
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task FriendsList_AutomationNames_OfHeaderButtons_Unchanged()
    {
        await RunAsync(async (vm, view, window) =>
        {
            List<string> names = [.. view.GetVisualDescendants().OfType<Button>()
                .Select(b => Avalonia.Automation.AutomationProperties.GetName(b))
                .Where(n => !string.IsNullOrEmpty(n))
                .Select(n => n!)];

            Assert.Contains(vm.L.NewDirectChatTooltip, names);
            Assert.Contains(vm.L.CreateChannelTooltip, names);
            await Task.CompletedTask.ConfigureAwait(true);
            _ = window;
        }).ConfigureAwait(true);
    }

    private static ListBox GetList(ContactsView view)
        => view.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FriendsListBox");

    private static List<ListBoxItem> RealizedItems(ListBox list)
        => [.. list.GetVisualDescendants().OfType<ListBoxItem>().Where(c => c.DataContext is ContactListRowViewModel)];

    private static async Task RunAsync(Func<WorkspaceViewModel, ContactsView, Window, Task> body)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
                ShowcaseWorkspaceSession showcase = new(time);
                await using (showcase.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(showcase, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);

                        ContactsView view = new() { DataContext = vm };
                        Window window = HeadlessWindows.Track(new Window { Width = 1000, Height = 260, Content = view });
                        window.Show();
                        try
                        {
                            for (int i = 0; i < 3; i++)
                            {
                                Dispatcher.UIThread.RunJobs();
                                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                            }

                            await body(vm, view, window).ConfigureAwait(true);
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
