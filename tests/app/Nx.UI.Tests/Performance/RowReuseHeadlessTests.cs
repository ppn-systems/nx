// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Selection;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Controls.Lists;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>
/// The message list and the chat list build a row once and give it another item later: how many they build, what a
/// row that is given back still holds and answers to, and that a reused row is as high as a new one.
/// </summary>
[Collection("Headless")]
public sealed class RowReuseHeadlessTests
{
    private const string Secret = "tin-mật";

    [Fact]
    public Task Messages_AreScrolledToTheStartAndBack_WithoutBuildingRows()
        => MessagesAsync(500, 900, async (host, list) =>
        {
            ScrollViewer scroll = Scroll(list);
            HashSet<Control> seen = [];
            Sweep(host, scroll, 2000, seen);
            int warm = seen.Count;

            Sweep(host, scroll, double.PositiveInfinity, seen);

            Assert.InRange(seen.Count - warm, 0, 40);
            Assert.True(list.GetRealizedContainers().Count() < 60);
            AssertPoolIsAScreenAtMost(list);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task Chats_AreScrolledToTheEndAndBack_WithoutBuildingRows()
        => ChatsAsync(300, 1320, async (host, list, window) =>
        {
            ScrollViewer scroll = Scroll(list);
            HashSet<Control> seen = [];
            Sweep(host, scroll, 2000, seen, down: true);
            int warm = seen.Count;

            Sweep(host, scroll, double.PositiveInfinity, seen, down: true);

            Assert.InRange(seen.Count - warm, 0, 30);
            Assert.True(list.GetRealizedContainers().Count() < 60);
            AssertPoolIsAScreenAtMost(list);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task NewMessagesAtTheEnd_BuildFewRows()
        => MessagesAsync(120, 900, async (host, list) =>
        {
            host.Workspace.MessageTimeline.ScrollToBottomCommand.Execute(null);
            host.Pump();
            HashSet<Control> seen = [.. Panel(list).Children];
            MessageTimelineViewModel timeline = host.Workspace.MessageTimeline;
            MessageEntryViewModel last = timeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();

            void Append(int number)
            {
                timeline.TimelineEntries.Add(Copy(last, $"mới {number}"));
                host.Pump();
                host.Workspace.MessageTimeline.ScrollToBottomCommand.Execute(null);
                host.Pump();
                seen.UnionWith(Panel(list).Children);
            }

            // A row added at the end is no jump: the one that was last stays where it was.
            Control? held = list.ContainerFromItem(last);
            int before = seen.Count;
            Append(0);
            Assert.Same(held, list.ContainerFromItem(last));
            Assert.InRange(seen.Count - before, 0, 1);

            for (int i = 1; i <= 50; i++)
            {
                Append(i);
            }

            Assert.InRange(seen.Count - before, 0, 10);
            AssertPoolIsAScreenAtMost(list);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData("scrolled")]
    [InlineData("removed")]
    [InlineData("recalled")]
    [InlineData("left")]
    public Task WhatLeavesTheList_IsInNoRow(string how)
        => MessagesAsync(120, 900, async (host, list) =>
        {
            MessageTimelineViewModel timeline = host.Workspace.MessageTimeline;
            ScrollViewer scroll = Scroll(list);
            scroll.ScrollToEnd();
            host.Pump();
            MessageEntryViewModel[] shown = [.. list.GetRealizedContainers().Select(static c => c.DataContext).OfType<MessageEntryViewModel>()];
            Assert.NotEmpty(shown);
            string[] texts = [.. shown.Select(static e => e.Message.Body)];
            Assert.All(texts, text => Assert.Contains(Words(list), word => word.Contains(text, StringComparison.Ordinal)));

            switch (how)
            {
                case "scrolled":
                    scroll.Offset = default;
                    break;
                case "removed":
                    foreach (MessageEntryViewModel entry in shown)
                    {
                        _ = timeline.TimelineEntries.Remove(entry);
                    }

                    break;
                case "recalled":
                    foreach (MessageEntryViewModel entry in shown)
                    {
                        timeline.TimelineEntries[timeline.TimelineEntries.IndexOf(entry)] = Copy(entry, string.Empty, entry.MessageId);
                    }

                    break;
                default:
                    // A room that is left or opened: its rows are cleared.
                    timeline.TimelineEntries.Clear();
                    break;
            }

            host.Pump();

            Assert.All(texts, text => Assert.DoesNotContain(Words(list), word => word.Contains(text, StringComparison.Ordinal)));
            Assert.All(Pooled(list), static row =>
            {
                Assert.Null(row.DataContext);
                Assert.DoesNotContain(row.GetVisualDescendants().OfType<Image>(), static i => i.Source is not null);
            });
            if (how == "left")
            {
                Assert.Empty(Panel(list).Children);
            }

            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public async Task TheLockAndAClosedAccount_LeaveNoContentInAPooledRow()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher());
                await using (shell.ConfigureAwait(true))
                {
                    Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 700, Content = new AppShellView { DataContext = shell } });
                    PhoneRoom.AddTheme(window);
                    window.Show();
                    try
                    {
                        RowCostScene.Pump();
                        WorkspaceViewModel workspace = shell.ActiveWorkspace!;
                        await workspace.SelectRoomAsync(workspace.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
                        RowCostScene.Pump();
                        MessageTimelineViewModel timeline = workspace.MessageTimeline;
                        MessageEntryViewModel gone = timeline.TimelineEntries.OfType<MessageEntryViewModel>().Last(static e => e.Message.Body.Length > 0);
                        RowStackPanel[] panels = [.. window.GetVisualDescendants().OfType<RowStackPanel>()];
                        Assert.Equal(2, panels.Length);
                        _ = timeline.TimelineEntries.Remove(gone);
                        RowCostScene.Pump();

                        shell.IsWorkspaceLocked = true;
                        RowCostScene.Pump();

                        Control[] pooled = [.. panels.SelectMany(static p => p.Children).Where(static c => !c.IsVisible)];
                        Assert.NotEmpty(pooled);
                        Assert.All(pooled, static row => Assert.Null(row.DataContext));
                        Assert.DoesNotContain(
                            panels.SelectMany(static p => p.GetVisualDescendants()).OfType<TextBlock>(),
                            t => t.Text?.Contains(gone.Message.Body, StringComparison.Ordinal) == true);

                        // What a closed account does to the screen: nothing of it is shown any more.
                        shell.ActiveWorkspace = null;
                        RowCostScene.Pump();

                        Assert.All(panels, static p => Assert.Empty(p.Children));
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    [Fact]
    public Task APictureOfARowThatIsGivenBack_IsDropped()
        => ViewAsync(PhoneRoom.Messages("picture", "prose"), 900, async (host, list) =>
        {
            // Decoded off the UI thread.
            using CancellationTokenSource bound = new(TimeSpan.FromSeconds(30));
            while (!list.GetRealizedContainers().Any(static r => r.GetVisualDescendants().OfType<ThumbnailImage>().Any(static i => i.Source is not null)))
            {
                await Task.Delay(5, bound.Token).ConfigureAwait(true);
                host.Pump();
            }

            MessageTimelineViewModel timeline = host.Workspace.MessageTimeline;

            // One stays, so that the rows are pooled rather than dropped with the last of them.
            while (timeline.TimelineEntries.Count > 1)
            {
                timeline.TimelineEntries.RemoveAt(0);
            }

            host.Pump();

            Assert.NotEmpty(Pooled(list));
            Assert.All(Pooled(list), static row => Assert.DoesNotContain(row.GetVisualDescendants().OfType<Image>(), static i => i.Source is not null));
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task APooledRow_IsNotReached()
        => MessagesAsync(120, 900, async (host, list) =>
        {
            ScrollViewer scroll = Scroll(list);
            Sweep(host, scroll, 1500, []);
            Control[] pooled = [.. Pooled(list)];
            Assert.NotEmpty(pooled);

            Assert.All(pooled, static row =>
            {
                Assert.False(row.IsEffectivelyVisible);
                Assert.False(row.IsKeyboardFocusWithin);
            });
            Control[] live = [.. list.GetRealizedContainers()];
            Assert.Empty(live.Intersect(pooled));
            Assert.All(live, static row => Assert.NotNull(row.DataContext));
            Assert.All(pooled, row => Assert.Equal(-1, list.IndexFromContainer(row)));
            Assert.Equal(live.Length, AutomationTree.Rows(list).Count);
            for (double y = 1; y < list.Bounds.Height; y += 20)
            {
                Visual? hit = list.InputHitTest(new Point(list.Bounds.Width / 2, y)) as Visual;
                Assert.DoesNotContain(pooled, row => hit == row || (hit is not null && row.IsVisualAncestorOf(hit)));
            }

            // What is far from the view has no container, though a pooled one showed it before.
            Assert.Null(list.ContainerFromIndex(0));
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task ARowWithTheFocus_IsNotTakenAway()
        => MessagesAsync(120, 900, async (host, list) =>
        {
            ScrollViewer scroll = Scroll(list);
            scroll.ScrollToEnd();
            host.Pump();
            Control row = list.GetRealizedContainers().Last();
            object? item = row.DataContext;
            Control part = Focusable(row);
            Assert.True(part.Focus(NavigationMethod.Tab));

            scroll.Offset = default;
            host.Pump();

            Assert.Same(part, host.Window.FocusManager!.GetFocusedElement());
            Assert.Same(item, row.DataContext);
            Assert.DoesNotContain(row, Pooled(list));

            Assert.True(Focusable([.. list.GetRealizedContainers()]).Focus(NavigationMethod.Tab));
            host.Pump();
            Assert.False(row.IsKeyboardFocusWithin);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task SelectionMenuAndTextSelection_DoNotPassToTheNextItem()
        => ChatsAsync(80, 1320, async (host, list, window) =>
        {
            ScrollViewer scroll = Scroll(list);
            Control row = list.GetRealizedContainers().ElementAt(3);
            // Another row is selected: the selected one is where Tab enters the list, which the panel keeps.
            object? selected = list.GetRealizedContainers().ElementAt(5).DataContext;
            list.SelectedItem = selected;
            Border body = row.GetVisualDescendants().OfType<Border>().First(static b => b.ContextMenu is not null);
            body.ContextMenu!.Open(body);
            host();
            Assert.True(body.ContextMenu.IsOpen);

            for (double y = 0; y < 3000; y += 300)
            {
                scroll.Offset = scroll.Offset.WithY(y);
                host();
            }

            Assert.False(body.ContextMenu.IsOpen);
            Assert.All(list.GetRealizedContainers().Concat(Pooled(list)), static c => Assert.False(((ListBoxItem)c).IsSelected));
            Assert.Same(selected, list.SelectedItem);
            scroll.Offset = default;
            host();
            Assert.True(((ListBoxItem)list.ContainerFromItem(selected!)!).IsSelected);

            // Chosen while its row does not exist, after the list marked every child, the hidden ones too, as not
            // chosen: a row that was hidden must not take the choice back.
            list.Selection = new SelectionModel<object?>();
            host();
            object? far = ((System.Collections.IList)list.ItemsSource!)[60];
            list.SelectedItem = far;
            host();
            for (double y = 0; scroll.Offset.Y + 1 > y && y < 6000; y += 300)
            {
                scroll.Offset = scroll.Offset.WithY(y);
                host();
            }

            Assert.Same(far, list.SelectedItem);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task SelectedText_DoesNotPassToTheNextMessage()
        => MessagesAsync(120, 900, async (host, list) =>
        {
            ScrollViewer scroll = Scroll(list);
            scroll.ScrollToEnd();
            host.Pump();
            SelectableTextBlock text = list.GetRealizedContainers().Last().GetVisualDescendants().OfType<SelectableTextBlock>().First(static t => t.IsEffectivelyVisible);
            text.SelectAll();
            Assert.NotEqual(text.SelectionStart, text.SelectionEnd);

            Sweep(host, scroll, 3000, []);

            Assert.All(
                Panel(list).Children.SelectMany(static c => c.GetVisualDescendants().OfType<SelectableTextBlock>()),
                static t => Assert.Equal(t.SelectionStart, t.SelectionEnd));
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task AFingerThatIsDown_HoldsNothingOfTheNextMessage()
        => MessagesAsync(40, 390, async (host, list) =>
        {
            ScrollViewer scroll = Scroll(list);
            scroll.ScrollToEnd();
            host.Pump();
            MessageTimelineViewModel timeline = host.Workspace.MessageTimeline;
            ListBoxItem row = (ListBoxItem)list.GetRealizedContainers().Last();
            Control text = row.GetVisualDescendants().OfType<RichMessageTextControl>().Single(static t => t.IsEffectivelyVisible);
            Point at = text.TranslatePoint(new Point(10, text.Bounds.Height / 2), host.Window)!.Value;
            IHeadlessTouchPointer finger = host.Window.TouchBegin(at);
            host.Pump();

            // Another message takes the row while the finger is still down.
            MessageEntryViewModel entry = (MessageEntryViewModel)row.DataContext!;
            timeline.TimelineEntries[timeline.TimelineEntries.IndexOf(entry)] = Copy(entry, "tin khác");
            host.Pump();
            Assert.Same(row, list.GetRealizedContainers().Last());

            // The platform calls a press a hold after half a second.
            for (int i = 0; i < 50; i++)
            {
                await Task.Delay(20).ConfigureAwait(true);
                host.Pump();
            }

            Assert.False(timeline.ActionSheet.IsOpen);
            host.Window.TouchEnd(finger, at);
            host.Pump();
        });

    [Fact]
    public Task ARowReusedUnderThePointer_HasItsButtons()
        => ViewAsync(PhoneRoom.Messages("prose"), 900, async (host, list) =>
        {
            host.Window.Height = 1200;
            host.Pump();
            MessageTimelineViewModel timeline = host.Workspace.MessageTimeline;
            MessageEntryViewModel entry = timeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
            ListBoxItem row = (ListBoxItem)list.ContainerFromItem(entry)!;
            Control text = row.GetVisualDescendants().OfType<RichMessageTextControl>().Single(static t => t.IsEffectivelyVisible);
            host.Window.MouseMove(text.TranslatePoint(new Point(10, text.Bounds.Height / 2), host.Window)!.Value);
            host.Pump();
            Assert.NotEmpty(row.GetVisualDescendants().OfType<MessageActionsBar>());

            // The pointer stays where it is: nothing enters the row again.
            MessageEntryViewModel other = Copy(entry, "tin khác");
            timeline.TimelineEntries[timeline.TimelineEntries.IndexOf(entry)] = other;
            host.Pump();

            Assert.Same(row, list.ContainerFromItem(other));
            Assert.NotEmpty(row.GetVisualDescendants().OfType<MessageActionsBar>());
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task APress_DoesNotPassToTheNextItem()
        => ChatsAsync(80, 1320, async (host, list, window) =>
        {
            ScrollViewer scroll = Scroll(list);
            ListBoxItem row = (ListBoxItem)list.GetRealizedContainers().ElementAt(2);
            Point at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            host();
            list.SelectedItem = null;

            for (double y = 300; y < 3000; y += 300)
            {
                scroll.Offset = scroll.Offset.WithY(y);
                host();
            }

            window.MouseUp(at, MouseButton.Left);
            host();

            Assert.Null(list.SelectedItem);
            Assert.DoesNotContain(Panel(list).Children, static c => c.Classes.Contains(":pressed"));
            Assert.All(Pooled(list), static c => Assert.False(c.IsPointerOver));
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task AButtonThatIsDown_IsNotClickedForTheNextMessage()
        => ViewAsync(PhoneRoom.Messages("quote"), 900, async (host, list) =>
        {
            host.Window.Height = 1200;
            host.Pump();
            MessageTimelineViewModel timeline = host.Workspace.MessageTimeline;
            MessageEntryViewModel entry = timeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
            ListBoxItem row = (ListBoxItem)list.ContainerFromItem(entry)!;
            // A button the row keeps for every message it shows.
            Button card = row.GetVisualDescendants().OfType<QuoteReplyCardControl>().Single(static c => c.IsEffectivelyVisible)
                .GetVisualDescendants().OfType<Button>().First();
            Point at = card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), host.Window)!.Value;
            // A finger, which gives no focus before it lifts: a row with the focus is not reused.
            IHeadlessTouchPointer finger = host.Window.TouchBegin(at);
            host.Pump();

            IMessageRowActions next = Substitute.For<IMessageRowActions>();
            MessageEntryViewModel other = new(
                entry.Model with { Message = entry.Message with { MessageId = Guid.CreateVersion7() } },
                entry.Card,
                next);
            timeline.TimelineEntries[timeline.TimelineEntries.IndexOf(entry)] = other;
            host.Pump();
            Assert.Same(row, list.ContainerFromItem(other));

            host.Window.TouchEnd(finger, at);
            host.Pump();

            next.DidNotReceiveWithAnyArgs().JumpToQuote(default!);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task ATouchThatIsDown_DoesNotChooseTheNextConversation()
        => ChatsAsync(80, 390, async (host, list, window) =>
        {
            ConversationListViewModel chats = ((WorkspaceViewModel)list.FindAncestorOfType<ConversationListView>()!.DataContext!).ConversationList;
            ListBoxItem row = (ListBoxItem)list.ContainerFromIndex(2)!;
            Point at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
            object? chosen = list.SelectedItem;
            IHeadlessTouchPointer finger = window.TouchBegin(at);
            host();

            // Another conversation takes the row while the finger is still down.
            chats.Conversations[2] = chats.Conversations[^1];
            host();
            Assert.Same(row, list.ContainerFromIndex(2));
            window.TouchEnd(finger, at);
            host();

            Assert.Same(chosen, list.SelectedItem);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData(390)]
    [InlineData(1320)]
    public Task AReusedMessageRow_IsAsHighAsANewOne(int width)
        => ViewAsync(PhoneRoom.Messages(), width, async (host, list) =>
        {
            MessageTimelineViewModel timeline = host.Workspace.MessageTimeline;
            LocalizationService loc = new();
            TimelineEntryViewModel[] built = [.. timeline.TimelineEntries];
            MessageEntryViewModel first = built.OfType<MessageEntryViewModel>().First();
            TimelineEntryViewModel[] entries =
            [
                .. built,
                Copy(first, "ghi chú nội bộ", internalNote: true),
                Copy(first, "ghi chú nội bộ dài hơn nhiều, đủ để xuống dòng thêm một lần nữa trên màn hình hẹp của điện thoại và cả máy tính", internalNote: true),
                new DateSeparatorEntryViewModel("Thứ Tư, 23/12/2026"),
                new UnreadDividerEntryViewModel(loc.Get("HistoryGapRowName")),
                new SystemEventEntryViewModel("Một người đã vào phòng", "08:00"),
                new SystemEventEntryViewModel(string.Concat(Enumerable.Repeat("Một người đã vào phòng. ", 8)), "08:00"),
                new HistoryStartEntryViewModel("Đầu cuộc trò chuyện"),
                new GroupWelcomeEntryViewModel("Phòng chung", "PC", 1, null, "Mời", "Nhắc", "Trả lời"),
                Gap(loc),
            ];
            TimelineEntryViewModel keep = new DateSeparatorEntryViewModel("cuối");

            double Show(TimelineEntryViewModel entry)
            {
                timeline.TimelineEntries[0] = entry;
                host.Pump();
                Control row = list.ContainerFromIndex(0)!;
                Assert.Same(entry, row.DataContext);
                return row.Bounds.Height;
            }

            double Fresh(TimelineEntryViewModel entry)
            {
                // Emptied first: an emptied list keeps no row, so this one is new.
                timeline.TimelineEntries.Clear();
                host.Pump();
                timeline.TimelineEntries.Add(entry);
                timeline.TimelineEntries.Add(keep);
                host.Pump();
                return list.ContainerFromIndex(0)!.Bounds.Height;
            }

            double[] fresh = [.. entries.Select(Fresh)];
            int reused = 0;
            foreach (int[] order in new[] { Enumerable.Range(0, entries.Length).ToArray(), [.. Enumerable.Range(0, entries.Length).Reverse()] })
            {
                _ = Fresh(entries[order[0]]);
                Dictionary<Type, Control> rows = [];
                foreach (int i in order)
                {
                    Assert.Equal((entries[i].GetType().Name, i, fresh[i]), (entries[i].GetType().Name, i, Show(entries[i])));
                    Control row = list.ContainerFromIndex(0)!;
                    Type content = ((ListBoxItem)row).Presenter!.Child!.GetType();
                    reused += rows.TryGetValue(content, out Control? before) && before == row ? 1 : 0;
                    rows[content] = row;
                }
            }

            Assert.True(reused > entries.Length / 2, $"only {reused} rows were reused");
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData(390)]
    [InlineData(1320)]
    public Task AReusedChatRow_IsAsHighAsANewOne(int width)
        => ChatsAsync(12, width, async (host, list, window) =>
        {
            ConversationListViewModel chats = ((WorkspaceViewModel)list.FindAncestorOfType<ConversationListView>()!.DataContext!).ConversationList;
            ConversationListItemViewModel[] rows = [.. chats.Conversations];
            rows[1].MentionCount = 3;
            rows[2].IsMuted = true;
            rows[2].MuteText = "Đến 18:00";
            rows[3].DraftPreviewText = "Đang soạn";
            rows[4].PreviewPrefix = "Một người có tên rất dài: ";
            rows[4].PreviewText = string.Concat(Enumerable.Repeat("chiều nay họp ", 12));
            rows[5].HasStage = true;
            rows[5].StageText = "Đang tư vấn";
            rows[6].HasTaskBell = true;
            rows[6].TaskDueText = "Hôm nay";
            rows[7].HasPrimaryLabel = true;
            rows[8].TimestampText = string.Empty;
            rows[8].PreviewText = string.Empty;
            host();

            double Show(ConversationListItemViewModel item)
            {
                chats.Conversations[0] = item;
                host();
                Control row = list.ContainerFromIndex(0)!;
                Assert.Same(item, row.DataContext);
                return row.Bounds.Height;
            }

            double Fresh(ConversationListItemViewModel item)
            {
                chats.Conversations.Clear();
                host();
                chats.Conversations.Add(item);
                chats.Conversations.Add(rows[^1]);
                host();
                return list.ContainerFromIndex(0)!.Bounds.Height;
            }

            double[] fresh = [.. rows.Take(9).Select(Fresh)];
            _ = Fresh(rows[0]);
            Control reused = list.ContainerFromIndex(0)!;
            foreach (int i in Enumerable.Range(0, 9).Concat(Enumerable.Range(0, 9).Reverse()))
            {
                Assert.Equal((i, fresh[i]), (i, Show(rows[i])));
                Assert.Same(reused, list.ContainerFromIndex(0));
            }

            await Task.CompletedTask.ConfigureAwait(true);
        });

    private static Control Focusable(params Control[] rows)
        => rows.SelectMany(static row => row.GetVisualDescendants().OfType<Control>()).First(static c => c.Focusable && c is not PointerPart && c.IsEffectivelyVisible && c.IsEffectivelyEnabled);

    private static HistoryGapEntryViewModel Gap(LocalizationService loc)
    {
        ConstructorInfo made = typeof(HistoryGapEntryViewModel).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
        return (HistoryGapEntryViewModel)made.Invoke([1, loc.Get("HistoryGapRowName"), loc.Get("HistoryGapLoad"), loc.HistoryLoading, loc.HistoryFailed, true, null]);
    }

    private static MessageEntryViewModel Copy(MessageEntryViewModel row, string body, Guid? id = null, bool internalNote = false)
        => new(
            row.Model with
            {
                Message = row.Message with { MessageId = id ?? Guid.CreateVersion7(), Body = body, IsInternalNote = internalNote, IsRecalled = id is not null },
                Content = row.Model.Content with { ShownBody = body, BodySpans = [] },
            },
            row.Card,
            Substitute.For<IMessageRowActions>());

    private static RowStackPanel Panel(ListBox list) => list.GetVisualDescendants().OfType<RowStackPanel>().Single();

    private static ScrollViewer Scroll(ListBox list) => list.GetVisualDescendants().OfType<ScrollViewer>().First();

    private static IEnumerable<Control> Pooled(ListBox list) => Panel(list).Children.Where(static c => !c.IsVisible);

    // Everything a row says, hidden or not.
    private static IEnumerable<string> Words(ListBox list)
        => Panel(list).GetVisualDescendants().OfType<TextBlock>()
            .Select(static t => t.Text ?? string.Concat(t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(static r => r.Text) ?? []));

    private static void AssertPoolIsAScreenAtMost(ListBox list)
    {
        ScrollViewer scroll = Scroll(list);
        int screen = list.GetRealizedContainers().Count(c => c.TranslatePoint(new Point(0, c.Bounds.Height), scroll)!.Value.Y > 0
            && c.TranslatePoint(default, scroll)!.Value.Y < scroll.Bounds.Height);
        foreach (IGrouping<Type, Control> kind in Pooled(list).GroupBy(static c => ((ListBoxItem)c).Presenter!.Child!.GetType()))
        {
            // Rows differ in height, so another place of the list holds a few more or fewer of them.
            Assert.InRange(kind.Count(), 0, screen + 4);
        }
    }

    // Steps of a third of a screen over `far` pixels, or to the other end, and back.
    private static void Sweep(ConversationViewHost host, ScrollViewer scroll, double far, HashSet<Control> seen, bool down = false)
        => Sweep(host.Pump, scroll, far, seen, down);

    private static void Sweep(Action pump, ScrollViewer scroll, double far, HashSet<Control> seen, bool down = false)
    {
        if (!down)
        {
            scroll.ScrollToEnd();
        }

        pump();
        ListBox list = scroll.FindAncestorOfType<ListBox>()!;
        foreach (int direction in new[] { down ? 1 : -1, down ? -1 : 1 })
        {
            double went = 0;
            for (int steps = 0; went < far && steps < 2000; steps++)
            {
                double y = scroll.Offset.Y;
                scroll.Offset = scroll.Offset.WithY(Math.Clamp(y + (direction * 200), 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
                pump();
                seen.UnionWith(Panel(list).Children);
                if (Math.Abs(scroll.Offset.Y - y) < 0.5)
                {
                    break;
                }

                went += Math.Abs(scroll.Offset.Y - y);
            }
        }
    }

    private static Task MessagesAsync(int count, int width, Func<ConversationViewHost, ListBox, Task> body)
    {
        DateTimeOffset start = new(2026, 12, 23, 1, 0, 0, TimeSpan.Zero);
        ChatMessageItem[] messages = [.. Enumerable.Range(1, count).Select(i => new ChatMessageItem
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = PhoneRoom.Room,
            RoomSeq = i,
            SenderId = Guid.Parse("01930000-0000-7000-8000-0000000000a3"),
            SenderName = "An",
            IsMine = i % 3 == 0,
            Body = $"{Secret} {i:D4} " + string.Concat(Enumerable.Repeat("chiều nay họp ", i % 5)),
            CreatedAtUtc = start.AddSeconds(i),
        })];
        return ViewAsync(messages, width, body);
    }

    private static Task ViewAsync(IReadOnlyList<ChatMessageItem> messages, int width, Func<ConversationViewHost, ListBox, Task> body)
        => ConversationViewHost.RunAsync(
            () => PhoneRoom.OpenAsync(messages, compact: width < 700),
            async host =>
            {
                PhoneRoom.AddTheme(host.Window);
                host.Pump();
                await body(host, RowCostScene.Named(host.View, "TimelineListBox")).ConfigureAwait(true);
            },
            width);

    private static Task ChatsAsync(int rooms, int width, Func<Action, ListBox, Window, Task> body)
        => RowCostScene.RunListAsync(rooms, width, body);
}
