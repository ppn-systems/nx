// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Nx.UI.Core.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Conversations;

/// <summary>Blocks stand where the rows of the list will, while the first load runs.</summary>
[Collection("Headless")]
public sealed class ListPlaceholderHeadlessTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ASlowLoad_ShowsTheBlocksWithTheTabs_AndTheRowsReplaceThem(bool compact)
        => RunAsync(compact, async (server, time, vm, view, pump) =>
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = server.Holds();
            Task loading = vm.InitializeAsync();
            pump();

            Assert.NotEmpty(vm.ConversationList.FilterTabs);
            Control tabs = Part<Grid>(view, "FilterLine");
            Rect tabsBefore = tabs.Bounds;
            Assert.False(Skeleton(view).IsEffectivelyVisible);
            Advance(time, 200, pump);
            Assert.True(Skeleton(view).IsEffectivelyVisible);
            Assert.True(Part<TextBlock>(view, "EmptyListLoading").IsEffectivelyVisible);

            // The answer comes right after: the blocks stay their time, and no other state shows with them.
            answer.SetResult([EmptyListSession.Chat(), EmptyListSession.Chat("kênh hai", 2)]);
            await loading.ConfigureAwait(true);
            Advance(time, 299, pump);
            Assert.True(Skeleton(view).IsEffectivelyVisible);
            Assert.False(vm.ConversationList.HasNoChats);
            Assert.True(Part<Border>(view, "EmptyListSkeletonCover").Background is not null);

            Advance(time, 1, pump);
            Assert.False(Skeleton(view).IsEffectivelyVisible);
            Assert.False(vm.ConversationList.HasEmptyState);
            Assert.Equal(tabsBefore, tabs.Bounds);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AQuickAnswer_NeverShowsTheBlocks(bool compact)
        => RunAsync(compact, async (server, time, vm, view, pump) =>
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = server.Holds();
            bool shown = false;
            vm.ConversationList.Placeholder.PropertyChanged += (_, _) => shown = true;
            Task loading = vm.InitializeAsync();
            Advance(time, 199, pump);

            answer.SetResult([]);
            await loading.ConfigureAwait(true);
            Advance(time, 1000, pump);

            Assert.False(shown);
            Assert.True(vm.ConversationList.HasNoChats);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnEmptyAnswer_WaitsForTheBlocksToLeave(bool compact)
        => RunAsync(compact, async (server, time, vm, view, pump) =>
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = server.Holds();
            Task loading = vm.InitializeAsync();
            Advance(time, 250, pump);

            answer.SetResult([]);
            await loading.ConfigureAwait(true);
            pump();
            Assert.True(Skeleton(view).IsEffectivelyVisible);
            Assert.False(Part<TextBlock>(view, "EmptyListNoChats").IsEffectivelyVisible);

            Advance(time, 300, pump);
            Assert.False(Skeleton(view).IsEffectivelyVisible);
            Assert.True(Part<TextBlock>(view, "EmptyListNoChats").IsEffectivelyVisible);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AFailure_ShowsAtOnce(bool compact)
        => RunAsync(compact, async (server, time, vm, view, pump) =>
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = server.Holds();
            Task loading = vm.InitializeAsync();
            Advance(time, 210, pump);
            Assert.True(Skeleton(view).IsEffectivelyVisible);

            server.Connect(WorkspaceConnectionState.Reconnecting);
            answer.SetException(new InvalidOperationException("no answer"));
            _ = await Record.ExceptionAsync(() => loading).ConfigureAwait(true);
            pump();

            Assert.False(Skeleton(view).IsEffectivelyVisible);
            Assert.True(Part<TextBlock>(view, "EmptyListLoadFailed").IsEffectivelyVisible);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task StoredRows_ThatComeLate_AreNotCovered(bool compact)
        => RunAsync(compact, async (server, time, vm, view, pump) =>
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> disk = new();
            _ = server.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(disk.Task);
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = server.Holds();
            Task loading = vm.InitializeAsync();
            Advance(time, 250, pump);
            Assert.True(Skeleton(view).IsEffectivelyVisible);

            // Well within the time the blocks would otherwise stay.
            disk.SetResult([EmptyListSession.Chat()]);
            pump();

            Assert.False(Skeleton(view).IsEffectivelyVisible);
            Assert.False(vm.ConversationList.HasEmptyState);
            answer.SetResult([EmptyListSession.Chat()]);
            await loading.ConfigureAwait(true);
        });

    // The blocks of a row lie where the row will: the same pitch, and the circle where the picture is.
    [Theory]
    [InlineData(false, 340)]
    [InlineData(true, 390)]
    public Task TheBlocks_StandWhereTheRowsStand(bool compact, int width)
        => RunAsync(compact, async (server, time, vm, view, pump) =>
        {
            TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = server.Holds();
            Task loading = vm.InitializeAsync();
            Advance(time, 200, pump);
            SkeletonRows skeleton = Skeleton(view);
            double top = skeleton.TranslatePoint(default, view)!.Value.Y;
            double pitch = skeleton.Pitch;

            answer.SetResult([EmptyListSession.Chat(), EmptyListSession.Chat("kênh hai", 2)]);
            await loading.ConfigureAwait(true);
            Advance(time, 1000, pump);

            ListBoxItem[] rows = [.. Part<ListBox>(view, "ConversationsListBox").GetVisualDescendants().OfType<ListBoxItem>().OrderBy(static r => r.Bounds.Y)];
            Assert.Equal(2, rows.Length);
            Assert.InRange(Math.Abs(rows[1].Bounds.Y - rows[0].Bounds.Y - pitch), 0, 1);
            AvatarBadgeControl avatar = rows[0].GetVisualDescendants().OfType<AvatarBadgeControl>().First();
            double middle = avatar.TranslatePoint(new Point(0, avatar.Bounds.Height / 2), view)!.Value.Y;
            Assert.InRange(Math.Abs(middle - (top + (pitch / 2))), 0, 1);
        }, width);

    [Fact]
    public Task TheBlocks_AreOneVisualThatMovesNothingAndSaysNothing()
        => RunAsync(false, async (server, time, vm, view, pump) =>
        {
            _ = server.Holds();
            _ = vm.InitializeAsync();
            Advance(time, 200, pump);
            SkeletonRows skeleton = Skeleton(view);

            Assert.Empty(skeleton.GetVisualChildren());
            Assert.Null(skeleton.Transitions);
            Assert.False(skeleton.IsAnimating(Visual.OpacityProperty));
            Assert.False(skeleton.IsHitTestVisible);
            Assert.Equal(AccessibilityView.Raw, AutomationProperties.GetAccessibilityView(skeleton));
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(Part<TextBlock>(view, "EmptyListLoading")));
            await Task.CompletedTask.ConfigureAwait(true);
        });

    private static SkeletonRows Skeleton(ConversationListView view)
        => Part<SkeletonRows>(view, "EmptyListSkeleton");

    private static T Part<T>(ConversationListView view, string name)
        where T : Control
        => view.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Advance(FakeTimeProvider time, int milliseconds, Action pump)
    {
        time.Advance(TimeSpan.FromMilliseconds(milliseconds));
        pump();
    }

    private static async Task RunAsync(
        bool compact,
        Func<EmptyListSession, FakeTimeProvider, WorkspaceViewModel, ConversationListView, Action, Task> test,
        int width = 390)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                EmptyListSession server = new();
                FakeTimeProvider time = new();
                WorkspaceViewModel vm = server.Create(new LocalizationService { Locale = AppLocale.Vietnamese }, time);
                await using (vm.ConfigureAwait(true))
                {
                    vm.SetCompactLayout(compact);
                    ConversationListView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 844, Content = view });
                    Nx.UI.Tests.Timeline.PhoneRoom.AddTheme(window);
                    window.Show();
                    static void Pump()
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            Dispatcher.UIThread.RunJobs();
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                        }
                    }

                    try
                    {
                        Pump();
                        await test(server, time, vm, view, Pump).ConfigureAwait(true);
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
