// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>Where the time of a message stands: at the end of its last line when there is room, under it otherwise.</summary>
[Collection("Headless")]
public sealed class BubblePanelHeadlessTests
{
    private const double MetaWidth = 60;

    [Fact]
    public Task AShortText_HasTheTimeBesideIt()
        => RunAsync((_, text, meta) =>
        {
            Assert.True(meta.Bounds.Left >= text.DesiredSize.Width, "The time covers the text.");
            Assert.Equal(text.Bounds.Bottom, meta.Bounds.Bottom, 0.5);
        });

    [Fact]
    public Task ALineThatFillsTheBubble_HasTheTimeUnderIt()
        => RunAsync((panel, text, meta) =>
        {
            panel.MaxWidth = text.DesiredSize.Width + (MetaWidth / 2);
            Settle();

            Assert.True(meta.Bounds.Top >= text.Bounds.Bottom, "The time covers the text.");
            Assert.Equal(panel.Bounds.Width, meta.Bounds.Right, 0.5);
        });

    [Fact]
    public Task AnEditThatMakesTheTextLonger_MovesTheTime()
        => RunAsync((_, text, meta) =>
        {
            double left = meta.Bounds.Left;

            text.Spans = Words("Họp nhé cả nhà ơi");
            Settle();

            Assert.True(meta.Bounds.Left > left, "The time stayed where the shorter text ended.");
            Assert.True(meta.Bounds.Left >= text.DesiredSize.Width, "The time covers the text.");
        });

    private static async Task RunAsync(Action<BubblePanel, RichMessageTextControl, Control> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                RichMessageTextControl text = new() { Spans = Words("Họp nhé") };
                Border meta = new() { Width = MetaWidth, Height = 10, HorizontalAlignment = HorizontalAlignment.Right };
                BubblePanel panel = new() { HorizontalAlignment = HorizontalAlignment.Left, Children = { text, meta } };
                Window window = HeadlessWindows.Track(new Window { Width = 600, Height = 300, Content = panel });
                window.Show();
                try
                {
                    Settle();
                    body(panel, text, meta);
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static MessageTextSpan[] Words(string text) => [new(MessageTextSpanKind.Plain, text)];

    private static void Settle() => Dispatcher.UIThread.RunJobs();
}
