// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>What the message list does with the reader's position when the view model changes the timeline.</summary>
[Collection("Headless")]
public sealed class MessageListScrollHeadlessTests
{
    [Fact]
    public Task NewEntries_KeepTheListAtTheBottom_WhenItIsThere()
        => RunAsync((host, _) =>
        {
            ScrollToEnd(host);

            // A few pixels short of the end still counts as being there.
            ScrollViewer scroll = Scroller(host);
            scroll.Offset = new Vector(0, scroll.Offset.Y - 20);
            host.Pump();
            Assert.True(host.Workspace.MessageTimeline.IsAtBottom);

            // Entries with no scroll request of their own: the list follows because the collection changed.
            for (int i = 0; i < 3; i++)
            {
                host.Workspace.MessageTimeline.TimelineEntries.Add(new DateSeparatorEntryViewModel("mới " + i));
            }

            host.Pump();

            AssertAtEnd(host);
            Assert.True(IsInView(host, host.Workspace.MessageTimeline.TimelineEntries[^1]));
            return Task.CompletedTask;
        });

    [Fact]
    public Task APushedMessage_LeavesAReaderWhoScrolledUp_WhereTheyAre_UntilTheyAskForTheNewest()
        => RunAsync((host, raise) =>
        {
            ScrollToEnd(host);
            ScrollViewer scroll = Scroller(host);
            scroll.Offset = new Vector(0, 40);
            host.Pump();
            double offset = scroll.Offset.Y;

            raise(100);
            host.Workspace.MessageTimeline.TimelineEntries.Add(new DateSeparatorEntryViewModel("mới"));
            host.Pump();

            Assert.Equal(offset, scroll.Offset.Y, 1);
            Assert.Equal(1, host.Workspace.MessageTimeline.FloatingNewMessageCount);

            host.Workspace.MessageTimeline.ScrollToBottomCommand.Execute(null);
            host.Pump();

            AssertAtEnd(host);
            Assert.True(IsInView(host, host.Workspace.MessageTimeline.TimelineEntries[^1]));
            Assert.Equal(0, host.Workspace.MessageTimeline.FloatingNewMessageCount);
            return Task.CompletedTask;
        });

    [Fact]
    public Task ScrollingBackToTheEndByHand_ClearsTheNewMessageCount()
        => RunAsync((host, raise) =>
        {
            ScrollToEnd(host);
            Scroller(host).Offset = new Vector(0, 40);
            host.Pump();
            raise(100);
            host.Pump();
            Assert.Equal(1, host.Workspace.MessageTimeline.FloatingNewMessageCount);

            ScrollToEnd(host);

            Assert.True(host.Workspace.MessageTimeline.IsAtBottom);
            Assert.Equal(0, host.Workspace.MessageTimeline.FloatingNewMessageCount);
            return Task.CompletedTask;
        });

    [Fact]
    public Task JumpingToAMessage_BringsItsRowIntoView()
        => RunAsync((host, _) =>
        {
            TimelineEntryViewModel first = host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First();
            ScrollToEnd(host);
            Assert.False(IsInView(host, first));

            host.Workspace.Room.PinnedBannerMessageId = ((MessageEntryViewModel)first).MessageId;
            host.Workspace.MessageTimeline.JumpToPinnedMessageCommand.Execute(null);
            host.Pump();

            Assert.True(IsInView(host, first));
            return Task.CompletedTask;
        });

    [Fact]
    public Task TheListShownAgain_OrGivenAnotherViewModel_FollowsOnlyTheViewModelItShows()
        => RunAsync(async (host, _) =>
        {
            ChannelRecallMenuTimelineTests.Harness other = await CreateHarnessAsync().ConfigureAwait(true);
            await using (other.Vm.ConfigureAwait(true))
            {
                Fill(other);
                TimelineEntryViewModel firstOfOld = host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First();
                Guid firstOfOldId = ((MessageEntryViewModel)firstOfOld).MessageId;

                // Shown again: still follows.
                object? content = host.Window.Content;
                host.Window.Content = null;
                host.Pump();
                host.Window.Content = content;
                host.Pump();
                ScrollToEnd(host);
                for (int i = 0; i < 3; i++)
                {
                    host.Workspace.MessageTimeline.TimelineEntries.Add(new DateSeparatorEntryViewModel("mới " + i));
                }

                host.Pump();
                AssertAtEnd(host);

                // Another view model: the old one's requests no longer move the list.
                host.View.DataContext = other.Vm;
                host.Pump();
                ScrollViewer scroll = Scroller(host);
                scroll.Offset = new Vector(0, 40);
                host.Pump();
                double offset = scroll.Offset.Y;

                host.Workspace.MessageTimeline.ScrollToBottomCommand.Execute(null);
                host.Pump();
                Assert.Equal(offset, scroll.Offset.Y, 1);

                host.Workspace.Room.PinnedBannerMessageId = firstOfOldId;
                host.Workspace.MessageTimeline.JumpToPinnedMessageCommand.Execute(null);
                host.Pump();
                Assert.Equal(offset, scroll.Offset.Y, 1);

                // And the new one's do.
                other.Vm.MessageTimeline.ScrollToBottomCommand.Execute(null);
                host.Pump();
                AssertAtEnd(host);
            }
        });

    private static Task<ChannelRecallMenuTimelineTests.Harness> CreateHarnessAsync()
        => ChannelRecallMenuTimelineTests.Harness.CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true);

    private static void Fill(ChannelRecallMenuTimelineTests.Harness harness)
    {
        for (int seq = 2; seq <= 40; seq++)
        {
            harness.Raise(Peer(seq));
        }
    }

    private static ChatMessageItem Peer(int seq)
        => ChannelRecallMenuTimelineTests.Own() with { MessageId = Guid.CreateVersion7(), RoomSeq = seq, IsMine = false, Body = "Tin " + seq };

    private static async Task RunAsync(Func<ConversationViewHost, Action<int>, Task> body)
    {
        ChannelRecallMenuTimelineTests.Harness harness = await CreateHarnessAsync().ConfigureAwait(true);
        Fill(harness);
        await ConversationViewHost.RunAsync(harness.Vm, host => body(host, seq => harness.Raise(Peer(seq)))).ConfigureAwait(true);
    }

    private static ListBox List(ConversationViewHost host) => host.Find<ListBox>("TimelineListBox");

    private static ScrollViewer Scroller(ConversationViewHost host) => List(host).GetVisualDescendants().OfType<ScrollViewer>().First();

    /// <summary>Scrolls the way a reader does; repeated because a virtualized extent is an estimate until the rows exist.</summary>
    private static void ScrollToEnd(ConversationViewHost host)
    {
        ScrollViewer scroll = Scroller(host);
        for (int i = 0; i < 4; i++)
        {
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            host.Pump();
        }

        Assert.True(scroll.Extent.Height > scroll.Viewport.Height * 2);
        AssertAtEnd(host);
    }

    private static void AssertAtEnd(ConversationViewHost host)
    {
        ScrollViewer scroll = Scroller(host);
        Assert.InRange(scroll.Extent.Height - scroll.Viewport.Height - scroll.Offset.Y, -1, 24);
    }

    private static bool IsInView(ConversationViewHost host, TimelineEntryViewModel entry)
    {
        ScrollViewer scroll = Scroller(host);
        return List(host).ContainerFromItem(entry) is { IsVisible: true } row
            && row.TranslatePoint(default, scroll) is { } top
            && top.Y < scroll.Viewport.Height
            && top.Y + row.Bounds.Height > 0;
    }
}
