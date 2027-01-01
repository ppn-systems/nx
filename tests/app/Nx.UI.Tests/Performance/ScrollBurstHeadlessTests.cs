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
using Nx.UI.Tests.Timeline;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>Messages that arrive together scroll the message list to its end once.</summary>
[Collection("Headless")]
public sealed class ScrollBurstHeadlessTests
{
    [Fact]
    public async Task MessagesThatArriveTogether_BringTheNewestIntoViewOnce()
    {
        ChannelRecallMenuTimelineTests.Harness harness = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        for (int seq = 2; seq <= 40; seq++)
        {
            harness.Raise(Peer(seq));
        }

        await ConversationViewHost.RunAsync(harness.Vm, host =>
        {
            ListBox list = host.Find<ListBox>("TimelineListBox");
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            for (int i = 0; i < 4; i++)
            {
                scroll.Offset = new Vector(0, scroll.Extent.Height);
                host.Pump();
            }

            Assert.True(host.Workspace.MessageTimeline.IsAtBottom);
            int brought = 0;
            list.AddHandler(Control.RequestBringIntoViewEvent, (_, _) => brought++, handledEventsToo: true);

            for (int round = 1; round <= 2; round++)
            {
                brought = 0;
                for (int i = 0; i < 10; i++)
                {
                    harness.Raise(Peer((round * 100) + i));
                }

                host.Pump();

                // One scroll, which the panel may report twice when it had to build the row; ten would be one for each message.
                Assert.InRange(brought, 1, 2);
                Assert.InRange(scroll.Extent.Height - scroll.Viewport.Height - scroll.Offset.Y, -1, 24);
                Assert.NotNull(list.ContainerFromItem(host.Workspace.MessageTimeline.TimelineEntries[^1]));
            }

            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AnImportedRowAndANewMessageThatArriveTogether_LeaveAReaderAtTheEndThere()
    {
        ChannelRecallMenuTimelineTests.Harness harness = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        for (int seq = 2; seq <= 40; seq++)
        {
            harness.Raise(Peer(seq));
        }

        await ConversationViewHost.RunAsync(harness.Vm, host =>
        {
            ListBox list = host.Find<ListBox>("TimelineListBox");
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            for (int i = 0; i < 4; i++)
            {
                scroll.Offset = new Vector(0, scroll.Extent.Height);
                host.Pump();
            }

            Assert.True(host.Workspace.MessageTimeline.IsAtBottom);

            // The imported row goes above and asks to keep the message that was first; the new one then asks for the end.
            harness.Raise(Peer(-5) with { CreatedAtUtc = ChannelRecallMenuTimelineTests.Own().CreatedAtUtc.AddDays(-1) });
            harness.Raise(Peer(41));
            host.Pump();

            Assert.InRange(scroll.Extent.Height - scroll.Viewport.Height - scroll.Offset.Y, -1, 24);
            Assert.True(host.Workspace.MessageTimeline.IsAtBottom);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    private static ChatMessageItem Peer(int seq)
        => ChannelRecallMenuTimelineTests.Own() with { MessageId = Guid.CreateVersion7(), RoomSeq = seq, IsMine = false, Body = "Tin " + seq };
}
