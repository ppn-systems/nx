// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

/// <summary>The attachment card hugs the leading edge of a bubble wider than the card.</summary>
[Collection("Headless")]
public sealed class AttachmentAlignmentHeadlessTests
{
    [Fact]
    public async Task FileAttachment_InWideBubble_LeftEdgeEqualsTextLeftEdge()
    {
        ChatAttachmentPreview attachment = ChatAttachmentPreview.Create(Guid.NewGuid(), "Ke_Hoach.pdf", "application/pdf", 655360);
        await AssertLeftAlignedAsync(attachment);
    }

    [Fact]
    public async Task ImageAttachment_InWideBubble_LeftEdgeEqualsTextLeftEdge()
    {
        ChatAttachmentPreview attachment = ChatAttachmentPreview.Create(Guid.NewGuid(), "a.png", "image/png", 2048);
        await AssertLeftAlignedAsync(attachment);
    }

    private static async Task AssertLeftAlignedAsync(ChatAttachmentPreview attachment)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                MessageEntryViewModel entry = CreateEntry(attachment);
                TextBlock text = new()
                {
                    Text = new string('x', 400),
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                };
                AttachmentPreviewControl control = new() { DataContext = entry };
                StackPanel host = new() { Width = 620 };
                host.Children.Add(text);
                host.Children.Add(control);
                Window window = HeadlessWindows.Track(new Window { Width = 700, Height = 600, Content = host });
                window.Show();
                try
                {
                    HeadlessPump.Run();
                    StackPanel card = control.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "AttachmentCard");
                    double textLeft = text.TranslatePoint(new Point(0, 0), host)!.Value.X;
                    double cardLeft = card.TranslatePoint(new Point(0, 0), host)!.Value.X;
                    Assert.InRange(Math.Abs(cardLeft - textLeft), 0, 0.5);
                    Assert.True(card.Bounds.Width < 620, $"card width {card.Bounds.Width}");
                }
                finally
                {
                    window.Close();
                }

                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static MessageEntryViewModel CreateEntry(ChatAttachmentPreview attachment)
        => TimelineRowFactory.Create(attachment);

}
