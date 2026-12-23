// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>A finger reaches the actions of a message by holding its bubble.</summary>
[Collection("Headless")]
public sealed class PhoneMessageTouchHeadlessTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task HoldingABubble_OpensTheMessageMenu_WithWhatAPointerGetsOnHover(int row)
    {
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync(PhoneRoom.Messages("prose")).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, async host =>
        {
            // The bubble is hit only when it is painted, as the application paints it.
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Control message = Rows(host)[row];
            MessageActionsBar bar = message.GetVisualDescendants().OfType<MessageActionsBar>().Single();
            Flyout menu = (Flyout)bar.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "MoreButton").Flyout!;
            Assert.False(bar.IsEffectivelyVisible);

            Point at = Centre(host, message.GetVisualDescendants().OfType<RichMessageTextControl>().Single());
            await HoldAsync(host, at, () => menu.IsOpen)
                .ConfigureAwait(true);

            Assert.True(menu.IsOpen);
            Control content = (Control)menu.Content!;
            Button[] shown = [.. content.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible)];
            Assert.Contains(shown, static b => b.Name == "TouchReplyButton");
            Assert.Contains(shown, static b => b.Name == "TouchShareButton");
            // The reactions a pointer finds on the bubble: the six of the picker, or the single like.
            MessageEntryViewModel entry = (MessageEntryViewModel)message.DataContext!;
            if (entry.HasReactionPicker)
            {
                Assert.Equal(entry.ReactionChoices.Select(static c => c.Emoji), shown.Select(static b => b.Content).OfType<string>());
            }
            else
            {
                Assert.Contains(shown, static b => b.Name == "TouchQuickReactButton");
            }
            Assert.Contains(shown, static b => b.Name == "CopyMessageTextButton");

            // Opened again from the hover button, the menu is the pointer's one.
            menu.Hide();
            host.Pump();
            menu.ShowAt(message);
            host.Pump();
            Assert.DoesNotContain(content.GetVisualDescendants().OfType<Button>(), static b => b.Name == "TouchReplyButton" && b.IsEffectivelyVisible);
            menu.Hide();
        }, width: 360).ConfigureAwait(true);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task HoldingAFile_OpensTheMenu_AndNotTheFile()
    {
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync(PhoneRoom.Messages("file")).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, async host =>
        {
            // The bubble is hit only when it is painted, as the application paints it.
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Control message = Rows(host)[0];
            MessageActionsBar bar = message.GetVisualDescendants().OfType<MessageActionsBar>().Single();
            Flyout menu = (Flyout)bar.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "MoreButton").Flyout!;
            Button openRow = message.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "AttachmentOpenRow");
            int opened = 0;
            openRow.Click += (_, _) => opened++;

            await HoldAsync(host, Centre(host, openRow), () => menu.IsOpen).ConfigureAwait(true);

            Assert.True(menu.IsOpen);
            Assert.Equal(0, opened);
            menu.Hide();
        }, width: 360).ConfigureAwait(true);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task OnADesktop_ThePointerEnteringAMessage_MovesAndResizesNothing()
    {
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync(PhoneRoom.Messages("prose"), compact: false).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            foreach (Control message in Rows(host))
            {
                Control bubble = message.GetVisualDescendants().OfType<Border>().Single(static b => b.Name == "Bubble");
                Assert.True(message.GetVisualDescendants().OfType<MessageActionsBar>().Single().IsEffectivelyVisible);
                Rect before = new(bubble.TranslatePoint(default, host.Window)!.Value, bubble.Bounds.Size);

                host.Window.MouseMove(Centre(host, bubble));
                host.Pump();

                Assert.True(message.IsPointerOver);
                Assert.Equal(before, new Rect(bubble.TranslatePoint(default, host.Window)!.Value, bubble.Bounds.Size));
            }

            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    private static Control[] Rows(ConversationViewHost host)
        => [.. host.View.GetVisualDescendants().OfType<Border>()
            .Where(static b => b is IncomingMessageRow or OutgoingMessageRow && b.DataContext is MessageEntryViewModel)];

    private static Point Centre(ConversationViewHost host, Control control)
        => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;

    // The platform waits a real half second before it calls a press a hold.
    private static async Task HoldAsync(ConversationViewHost host, Point at, Func<bool> held)
    {
        IHeadlessTouchPointer finger = host.Window.TouchBegin(at);
        Stopwatch waited = Stopwatch.StartNew();
        while (!held() && waited.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(20).ConfigureAwait(true);
            host.Pump();
        }

        host.Window.TouchEnd(finger, at);
        host.Pump();
    }
}
