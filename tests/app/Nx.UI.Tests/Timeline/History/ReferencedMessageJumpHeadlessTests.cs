// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.History;

/// <summary>A quote of a much older message, tapped on the real view.</summary>
[Collection("Headless")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
public sealed class ReferencedMessageJumpHeadlessTests
{
    [Fact]
    public async Task TappingAQuote_BringsTheOlderMessageIntoView_AndThePillLeadsBack()
    {
        const int count = 700;
        Guid target = HistoryServerDouble.Message(HistoryServerDouble.Room, 100).MessageId;
        HistoryServerDouble server = new(count: count);
        server.All[count - 1] = server.All[count - 1] with { QuoteReply = new QuoteReplyPreview(target, "Anna", "quoted") };
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, host =>
        {
            ListBox list = host.Find<ListBox>("TimelineListBox");
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            vm.MessageTimeline.ScrollToBottomCommand.Execute(null);
            host.Pump();

            Row(vm, server.All[count - 1].MessageId).JumpToQuoteCommand.Execute(null);
            host.Pump();

            Assert.True(InView(list, scroll, target));
            Assert.False(vm.MessageTimeline.IsAtBottom);
            Button pill = Pill(host, vm);
            Assert.True(pill.IsEffectivelyVisible);

            server.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(HistoryServerDouble.Message(HistoryServerDouble.Room, count));
            host.Pump();

            Assert.True(InView(list, scroll, target));
            Assert.Equal(1, vm.MessageTimeline.FloatingNewMessageCount);

            pill.Command!.Execute(pill.CommandParameter);
            host.Pump();

            Assert.True(InView(list, scroll, HistoryServerDouble.Message(HistoryServerDouble.Room, count).MessageId));
            Assert.True(vm.MessageTimeline.IsAtBottom);
            Assert.False(pill.IsEffectivelyVisible);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AJumpThatStaysAtTheEnd_LeavesNoPillForALaterScroll()
    {
        HistoryServerDouble server = new();
        server.All[^1] = server.All[^1] with { QuoteReply = new QuoteReplyPreview(server.All[^2].MessageId, "Anna", "quoted") };
        WorkspaceViewModel vm = await server.OpenAsync().ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, host =>
        {
            ListBox list = host.Find<ListBox>("TimelineListBox");
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            vm.MessageTimeline.ScrollToBottomCommand.Execute(null);
            host.Pump();

            Row(vm, server.All[^1].MessageId).JumpToQuoteCommand.Execute(null);
            host.Pump();
            scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y - 250);
            host.Pump();

            Assert.False(vm.MessageTimeline.IsAtBottom);
            Assert.False(vm.MessageTimeline.ShowsFloatingPill);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    private static MessageEntryViewModel Row(WorkspaceViewModel vm, Guid messageId)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == messageId);

    private static Button Pill(ConversationViewHost host, WorkspaceViewModel vm)
        => host.View.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.MessageTimeline.ScrollToBottomCommand);

    private static bool InView(ListBox list, ScrollViewer scroll, Guid messageId)
        => list.GetRealizedContainers().Any(c => c.DataContext is MessageEntryViewModel m
            && m.MessageId == messageId
            && c.TranslatePoint(default, scroll) is { } top
            && top.Y < scroll.Viewport.Height
            && top.Y + c.Bounds.Height > 0);
}
