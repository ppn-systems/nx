// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures.Scenes;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>No part of a message is wider than the list on a phone.</summary>
[Collection("Headless")]
public sealed class PhoneMessageLayoutHeadlessTests
{
    [Theory]
    [InlineData("unbroken", 320)]
    [InlineData("unbroken", 360)]
    [InlineData("unbroken", 390)]
    [InlineData("prose", 320)]
    [InlineData("prose", 360)]
    [InlineData("prose", 390)]
    [InlineData("picture", 320)]
    [InlineData("picture", 360)]
    [InlineData("picture", 390)]
    [InlineData("video", 320)]
    [InlineData("video", 360)]
    [InlineData("video", 390)]
    [InlineData("file", 320)]
    [InlineData("file", 360)]
    [InlineData("file", 390)]
    [InlineData("quote", 320)]
    [InlineData("quote", 360)]
    [InlineData("quote", 390)]
    [InlineData("reactions", 320)]
    [InlineData("reactions", 360)]
    [InlineData("reactions", 390)]
    [InlineData("system", 320)]
    [InlineData("system", 360)]
    [InlineData("system", 390)]
    [InlineData("failed", 320)]
    [InlineData("failed", 360)]
    [InlineData("failed", 390)]
    [InlineData("poll", 320)]
    [InlineData("poll", 360)]
    [InlineData("poll", 390)]
    [InlineData("pollLong", 320)]
    [InlineData("pollLong", 360)]
    [InlineData("pollLong", 390)]
    [InlineData("pollEnded", 320)]
    [InlineData("pollEnded", 360)]
    [InlineData("pollEnded", 390)]
    public async Task EveryPartOfAMessage_StaysInsideTheList(string kind, int width)
    {
        IReadOnlyList<ChatMessageItem> messages = PhoneRoom.Messages(kind);
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(messages), host =>
        {
            // Tall enough for two polls of ten options to be built.
            host.Window.Height = 5000;
            host.Pump();

            ListBox list = host.Find<ListBox>("TimelineListBox");
            ListBoxItem[] rows = [.. list.GetVisualDescendants().OfType<ListBoxItem>()
                .Where(i => i.DataContext is ViewModels.Workspace.Timeline.Rows.MessageEntryViewModel or ViewModels.Workspace.Timeline.Rows.SystemEventEntryViewModel)];
            Assert.Equal(messages.Count, rows.Length);

            List<string> outside = [];
            foreach (Control part in rows.SelectMany(static r => r.GetVisualDescendants().OfType<Control>())
                         .Where(static c => c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Opacity > 0))
            {
                Matrix toList = part.TransformToVisual(list)!.Value;
                Rect drawn = new Rect(part.Bounds.Size).TransformToAABB(toList);
                if (drawn.Left < -0.5 || drawn.Right > list.Bounds.Width + 0.5)
                {
                    outside.Add($"{part.GetType().Name} {part.Name} {drawn.Left:0}..{drawn.Right:0} of {list.Bounds.Width:0}");
                }

                // Cut by the slot it was given: it wanted more than its parent has, so the parent draws over its edge.
                if (part.GetVisualParent() is Control parent && part.Bounds.Right > parent.Bounds.Width + 0.5 && part.Margin.Right >= 0)
                {
                    outside.Add($"{part.GetType().Name} {part.Name} ends at {part.Bounds.Right:0} in a {parent.GetType().Name} of {parent.Bounds.Width:0}");
                }
            }

            // Text that neither wraps nor ends in an ellipsis is cut where its box ends.
            outside.AddRange(rows.SelectMany(static r => r.GetVisualDescendants().OfType<TextBlock>())
                .Where(static t => t.IsEffectivelyVisible && t.TextWrapping == TextWrapping.NoWrap && t.TextTrimming == TextTrimming.None
                    && t.TextLayout.WidthIncludingTrailingWhitespace > t.Bounds.Width + 0.5)
                .Select(static t => $"text cut at {t.Bounds.Width:0} of {t.TextLayout.WidthIncludingTrailingWhitespace:0}: {t.Text ?? t.Inlines?.Text}"));

            Assert.True(outside.Count == 0, string.Join(Environment.NewLine, outside.Distinct()));
            return Task.CompletedTask;
        }, width).ConfigureAwait(true);
    }
}
