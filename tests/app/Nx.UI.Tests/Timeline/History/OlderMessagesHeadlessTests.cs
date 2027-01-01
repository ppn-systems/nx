// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.History;

/// <summary>The reader scrolls up in a long room on the real view.</summary>
[Collection("Headless")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
public sealed class OlderMessagesHeadlessTests
{
    [Fact]
    public async Task ComingNearTheTop_AsksForOnePage_AndTheFirstVisibleMessageStaysWhereItWas()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        // Held back, so that the place can be read before the page arrives.
        TaskCompletionSource<RoomHistoryPage> answer = new();
        server.Next.Enqueue(answer.Task);

        await ConversationViewHost.RunAsync(vm, host =>
        {
            ListBox list = host.Find<ListBox>("TimelineListBox");
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            vm.MessageTimeline.ScrollToBottomCommand.Execute(null);
            host.Pump();
            Assert.Empty(server.Asked);

            // Far enough that the first move does not load, then to within reach of the oldest row.
            for (int i = 0; i < 400 && server.Asked.Count == 0; i++)
            {
                scroll.Offset = scroll.Offset.WithY(Math.Max(0, scroll.Offset.Y - 250));
                host.Pump();
            }

            _ = Assert.Single(server.Asked);
            (Guid id, double top) = FirstVisible(list, scroll);
            answer.SetResult(new RoomHistoryPage(OpStatus.Ok, true, [.. server.All.GetRange(200, 50)]));
            host.Pump();

            Assert.Equal(250, HistoryServerDouble.Rows(vm).Length);
            (Guid idAfter, double topAfter) = FirstVisible(list, scroll);
            Assert.Equal(id, idAfter);
            Assert.InRange(topAfter - top, -1, 1);
            Assert.True(scroll.Offset.Y > 300);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AReloadThatDropsWhatTheReaderSaw_PutsThemAtTheOldestRowLeft()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await vm.MessageTimeline.History.LoadNearTopAsync().ConfigureAwait(true);
        _ = server.Session.SyncedChanges(HistoryServerDouble.Room).Returns((IReadOnlyList<ChatMessageItem>?)null);

        await ConversationViewHost.RunAsync(vm, async host =>
        {
            ListBox list = host.Find<ListBox>("TimelineListBox");
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            vm.MessageTimeline.ScrollToBottomCommand.Execute(null);
            host.Pump();
            list.ScrollIntoView(20);
            host.Pump();
            Assert.False(vm.MessageTimeline.IsAtBottom);
            // Coming this far up can load the page before; wait for the place to be read after it.
            (Guid seen, _) = FirstVisible(list, scroll);
            Assert.DoesNotContain(seen, server.Ids(250, 450));
            // What loads by itself once the reader is at the top stays out of this test.
            server.Next.Enqueue(new TaskCompletionSource<RoomHistoryPage>().Task);

            await vm.SyncWorkspaceAsync().ConfigureAwait(true);
            host.Pump();

            Assert.Equal(server.Ids(250, 450), HistoryServerDouble.Rows(vm));
            Assert.Equal(server.All[250].MessageId, FirstVisible(list, scroll).Id);
            Assert.False(vm.MessageTimeline.IsAtBottom);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AReloadThatDropsOnlyRowsAbove_KeepsTheReadersPlace()
    {
        HistoryServerDouble server = new();
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);
        await vm.MessageTimeline.History.LoadNearTopAsync().ConfigureAwait(true);
        _ = server.Session.SyncedChanges(HistoryServerDouble.Room).Returns((IReadOnlyList<ChatMessageItem>?)null);

        await ConversationViewHost.RunAsync(vm, async host =>
        {
            ListBox list = host.Find<ListBox>("TimelineListBox");
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            vm.MessageTimeline.ScrollToBottomCommand.Execute(null);
            host.Pump();
            for (int i = 0; i < 8; i++)
            {
                scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y - 250);
                host.Pump();
            }

            (Guid id, double top) = FirstVisible(list, scroll);
            Assert.Contains(id, server.Ids(250, 450));

            await vm.SyncWorkspaceAsync().ConfigureAwait(true);
            host.Pump();

            Assert.Equal(server.Ids(250, 450), HistoryServerDouble.Rows(vm));
            (Guid idAfter, double topAfter) = FirstVisible(list, scroll);
            Assert.Equal(id, idAfter);
            Assert.InRange(topAfter - top, -1, 1);
        }).ConfigureAwait(true);
    }

    private static (Guid Id, double Top) FirstVisible(ListBox list, ScrollViewer scroll)
        => list.GetRealizedContainers()
            .Where(static c => c.DataContext is MessageEntryViewModel)
            .Select(c => (((MessageEntryViewModel)c.DataContext!).MessageId, Top: c.TranslatePoint(default, scroll)!.Value.Y, c.Bounds.Height))
            .Where(c => c.Top + c.Height > 0)
            .OrderBy(static c => c.Top)
            .Select(static c => (c.MessageId, c.Top))
            .First();
}
