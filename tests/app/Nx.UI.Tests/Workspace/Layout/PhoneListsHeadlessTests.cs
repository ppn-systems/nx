// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Workspace.Layout;

/// <summary>The lists, menus and contacts of a phone: what stands out in a row, what can be pressed and what is read.</summary>
[Collection("Headless")]
public sealed class PhoneListsHeadlessTests
{
    [Fact]
    public Task AnUnreadRow_DiffersInWeightAndColour_AndAMutedRoomCountsInGrey()
        => RunAsync(390, AppLocale.Vietnamese, (vm, view, window) =>
        {
            ConversationListItemViewModel[] rows = [.. vm.ConversationList.Conversations.Take(3)];
            (rows[0].UnreadCount, rows[0].IsMuted, rows[0].IsMarkedUnread) = (3, false, false);
            (rows[1].UnreadCount, rows[1].IsMuted, rows[1].IsMarkedUnread) = (0, false, false);
            (rows[2].UnreadCount, rows[2].IsMuted, rows[2].IsMarkedUnread) = (120, true, false);
            Settle();

            TextBlock Text(ConversationListItemViewModel row, string kind) => Row(view, row).GetVisualDescendants().OfType<TextBlock>()
                .First(t => t.Classes.Contains(kind) && t.IsEffectivelyVisible);

            Assert.Equal(FontWeight.Bold, Text(rows[0], "rowTitle").FontWeight);
            Assert.NotEqual(FontWeight.Bold, Text(rows[1], "rowTitle").FontWeight);
            Assert.NotEqual(Color(Text(rows[1], "rowTime").Foreground), Color(Text(rows[0], "rowTime").Foreground));
            Assert.Equal(Resource(view, "Nx.Accent"), Color(Text(rows[0], "rowTime").Foreground));

            Border Count(ConversationListItemViewModel row) => Row(view, row).GetVisualDescendants().OfType<Border>()
                .First(static b => b.Classes.Contains("count") && b.IsEffectivelyVisible);

            Assert.Equal(Resource(view, "Nx.TextMuted"), Color(Count(rows[2]).Background));
            Assert.NotEqual(Resource(view, "Nx.TextMuted"), Color(Count(rows[0]).Background));
        });

    [Theory]
    [InlineData(320, AppLocale.English)]
    [InlineData(360, AppLocale.Vietnamese)]
    [InlineData(390, AppLocale.Vietnamese)]
    public Task OnAPhone_WhatIsPressedIsTallAndWide_AndNoTextIsSmall(int width, AppLocale locale)
        => RunAsync(width, locale, async (vm, view, window) =>
        {
            ConversationListItemViewModel[] rows = [.. vm.ConversationList.Conversations.Take(2)];
            rows[0].UnreadCount = 120;
            rows[1].MentionCount = 1;
            rows[1].UnreadCount = 4;
            Settle();
            AssertPhoneSized(view.GetVisualDescendants().OfType<ConversationListView>().Single(static v => v.IsEffectivelyVisible), "chats");

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Settle();
            AssertPhoneSized(view.GetVisualDescendants().OfType<ConversationListView>().Single(static v => v.IsEffectivelyVisible), "customers");

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            foreach (ContactsSubTab tab in Enum.GetValues<ContactsSubTab>())
            {
                vm.Contacts.ActiveSubTab = tab;
                Settle();
                AssertPhoneSized(view.GetVisualDescendants().OfType<ContactsView>().Single(), tab.ToString());
            }
        });

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public Task OnTheNarrowestPhone_TheContactsTabsWithThreeDigitCounts_AreNotCut(AppLocale locale)
        => RunAsync(320, locale, async (vm, view, window) =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            vm.Contacts.Requests.IncomingRequestsCount = 120;
            vm.Contacts.Requests.GroupInvitationsCount = 120;
            Settle();

            Button[] tabs = [.. view.GetVisualDescendants().OfType<Button>().Where(static b => b.Classes.Contains("contacts-tab") && b.IsEffectivelyVisible)];
            Assert.Equal(4, tabs.Length);
            Assert.All(tabs, AssertNotCut);
        });

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public Task OnAPhone_TheSheetOfEachList_FitsAt360(AppLocale locale)
        => RunAsync(360, locale, (vm, view, window) =>
        {
            foreach (FilterSheetKind kind in (FilterSheetKind[])[FilterSheetKind.Inbox, FilterSheetKind.CustomerSteps, FilterSheetKind.CustomerBook])
            {
                vm.FilterSheet.Open(kind);
                Settle();
                Border sheet = view.GetVisualDescendants().OfType<Border>().Single(static b => b.Name == "FilterSheet" && b.IsEffectivelyVisible);
                Rect place = new(sheet.TranslatePoint(default, window)!.Value, sheet.Bounds.Size);
                Assert.Equal(window.Height, place.Bottom, 0.5);
                Assert.True(place.Width <= 360);
                foreach (string name in (string[])["FilterSheetCloseButton", "FilterSheetClearButton", "FilterSheetDoneButton"])
                {
                    Button button = sheet.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
                    Assert.True(button.Bounds.Height >= 44 && button.Bounds.Width >= 44, $"{kind} {name}: {button.Bounds.Size}");
                    AssertNotCut(button);
                }

                vm.FilterSheet.CloseCommand.Execute(null);
            }
        });

    [Fact]
    public Task ThePlusMenu_HoldsWhatCreatesAndTheContacts_AndTheOtherEntriesStandUnderMore()
        => RunAsync(390, AppLocale.Vietnamese, (vm, view, window) =>
        {
            (string? Name, object? Command)[] Items(string name)
            {
                Button button = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
                button.Flyout!.ShowAt(button);
                Settle();
                (string? Name, object? Command)[] items = [.. ((Control)((Flyout)button.Flyout).Content!).GetLogicalDescendants().OfType<Button>()
                    .Where(static b => b.Classes.Contains("menuItem")).Select(static b => (b.Name, (object?)b.Command))];
                button.Flyout.Hide();
                return items;
            }

            Assert.Equal(
                (object?[])[vm.NewDirectChatDialog.OpenCommand, vm.CreateGroupDialog.OpenCommand, vm.SwitchSectionCommand],
                Items("MobileListPlusButton").Select(static item => item.Command));
            string?[] more = [.. Items("ConversationMoreButton").Select(static item => item.Name)];
            Assert.Contains("MobileBrowseGroupsItem", more);
            Assert.Contains("MobileOverseeItem", more);
        });

    [Theory]
    [InlineData(320, true, AppLocale.Vietnamese)]
    [InlineData(320, true, AppLocale.English)]
    [InlineData(1100, false, AppLocale.Vietnamese)]
    public Task ACustomerRow_WritesItsStepAndDueTaskOnAPhoneOnly(int width, bool compact, AppLocale locale)
        => RunAsync(width, locale, async (vm, view, window) =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Settle();
            ConversationListItemViewModel row = vm.ConversationList.Conversations[0];
            (row.HasStage, row.StageName) = (true, "Đang báo giá và chờ khách phản hồi");
            (row.HasTaskBell, row.IsTaskOverdue, row.TaskDueLine) = (true, true, "Quá hạn 28/12");
            Settle();

            Border border = Row(view, row);
            TextBlock[] line = [.. border.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.Name is "RowStep" or "RowDue" && t.IsEffectivelyVisible)];
            Assert.Equal(compact ? 2 : 0, line.Length);
            foreach (TextBlock text in line)
            {
                Point at = text.TranslatePoint(default, border)!.Value;
                Assert.True(at.X >= 0 && at.X + text.Bounds.Width <= border.Bounds.Width + 0.5, $"{text.Name} leaves the row");
                Assert.True(at.Y + text.Bounds.Height <= border.Bounds.Height + 0.5, $"{text.Name} is cut");
                Assert.True(text.FontSize >= 12);
            }

            if (compact)
            {
                // The words that name the task keep their place: only the step gives way.
                AssertNotCut(line.Single(static t => t.Name == "RowDue"));
            }
        }, compact);

    [Fact]
    public Task TheRowMenu_MutesTheRowsRoom_NotTheOpenOne()
        => RunAsync(390, AppLocale.Vietnamese, (vm, view, window) =>
        {
            ConversationListItemViewModel row = vm.ConversationList.Conversations.First(r => !r.IsMuted && r.RoomId != vm.Room.ActiveRoomId);
            Border border = Row(view, row);
            border.ContextMenu!.Open(border);
            Settle();
            MenuItem mute = border.ContextMenu.Items.OfType<MenuItem>().Single(m => (string?)m.Header == vm.L.QuickActionMuteLabel);

            mute.Command!.Execute(mute.CommandParameter);
            Settle();

            Assert.True(vm.Room.MuteDialog.IsOpen);
            Assert.Equal(row.RoomId, mute.CommandParameter);
            border.ContextMenu.Close();
        });

    private static void AssertPhoneSized(Control view, string where)
    {
        Button[] pressed = [.. view.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible && b.TemplatedParent is null)];
        Assert.All(pressed, b => Assert.True(
            b.Bounds.Height >= 44 && b.Bounds.Width >= 44,
            $"{where}: {b.Name} {string.Join(',', b.Classes)} is {b.Bounds.Width}x{b.Bounds.Height}"));
        foreach (TextBlock text in view.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
        {
            // The initials of a picture and the letters of its platform are drawn marks, sized with the picture.
            if (text.FindAncestorOfType<AvatarBadgeControl>() is null)
            {
                Assert.True(text.FontSize >= 12, $"{where}: '{text.Text}' is {text.FontSize}");
            }
        }
    }

    private static void AssertNotCut(Control control)
    {
        foreach (TextBlock text in control.GetVisualDescendants().OfType<TextBlock>().Prepend(control as TextBlock).OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible))
        {
            Assert.False(text.TextLayout.TextLines.Any(static l => l.HasCollapsed || l.HasOverflowed), $"'{text.Text}' is cut");
        }
    }

    private static Border Row(Control view, ConversationListItemViewModel row)
        => view.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("row") && ReferenceEquals(b.DataContext, row) && b.IsEffectivelyVisible);

    private static Color Color(IBrush? brush) => Assert.IsType<ISolidColorBrush>(brush, exactMatch: false).Color;

    private static Color Resource(Control control, string key)
    {
        Assert.True(control.TryFindResource(key, control.ActualThemeVariant, out object? brush));
        return Color((IBrush?)brush);
    }

    private static void Settle()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static Task RunAsync(int width, AppLocale locale, Action<WorkspaceViewModel, AppShellView, Window> body, bool compact = true)
        => RunAsync(width, locale, (vm, view, window) =>
        {
            body(vm, view, window);
            return Task.CompletedTask;
        }, compact);

    private static async Task RunAsync(int width, AppLocale locale, Func<WorkspaceViewModel, AppShellView, Window, Task> body, bool compact = true)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    shell.SetCompactLayout(compact);
                    await shell.AttachSessionAsync(new FakeWorkspaceSession(time)).ConfigureAwait(true);
                    WorkspaceViewModel vm = shell.ActiveWorkspace!;
                    vm.L.Locale = locale;
                    vm.BackToConversationListCommand.Execute(null);
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 844, Content = view }).Themed();
                    Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
                    window.Styles.Add(new StyleInclude(styles) { Source = styles });
                    window.Show();
                    try
                    {
                        Settle();
                        await body(vm, view, window).ConfigureAwait(true);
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
