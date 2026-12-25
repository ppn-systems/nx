// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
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
            Assert.Empty(message.GetVisualDescendants().OfType<MessageActionsBar>());

            Point at = Centre(host, message.GetVisualDescendants().OfType<RichMessageTextControl>().Single());
            await HoldAsync(host, at, () => MenuIsOpen(message))
                .ConfigureAwait(true);

            Assert.True(MenuIsOpen(message));
            Assert.False(message.GetVisualDescendants().OfType<MessageActionsBar>().Single().IsEffectivelyVisible);
            Flyout menu = Menu(message);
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
            Assert.All(shown, static b => Assert.True(b.Bounds.Width >= 44 && b.Bounds.Height >= 44, $"{b.Name} is {b.Bounds.Size}"));

            // Opened again from the hover button, the menu is the pointer's one.
            menu.Hide();
            host.Pump();
            menu.ShowAt(message);
            host.Pump();
            Assert.DoesNotContain(content.GetVisualDescendants().OfType<Button>(), static b => b.Name == "TouchReplyButton" && b.IsEffectivelyVisible);
            Button copy = content.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "CopyMessageTextButton");
            Assert.True(copy.Bounds.Height < 44, $"The pointer's menu grew to {copy.Bounds.Height}");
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
            Assert.Empty(message.GetVisualDescendants().OfType<MessageActionsBar>());
            Button openRow = message.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "AttachmentOpenRow");
            int opened = 0;
            openRow.Click += (_, _) => opened++;

            await HoldAsync(host, Centre(host, openRow), () => MenuIsOpen(message)).ConfigureAwait(true);

            Assert.True(MenuIsOpen(message));
            Assert.Equal(0, opened);
            Menu(message).Hide();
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
                PointerPart slot = message.GetVisualDescendants().OfType<PointerPart>().Single(static p => p.Name == "ActionsSlot");
                Assert.Empty(message.GetVisualDescendants().OfType<MessageActionsBar>());
                Rect before = new(bubble.TranslatePoint(default, host.Window)!.Value, bubble.Bounds.Size);
                Rect room = new(slot.TranslatePoint(default, host.Window)!.Value, slot.Bounds.Size);
                double height = message.Bounds.Height;

                host.Window.MouseMove(Centre(host, bubble));
                host.Pump();

                Assert.True(message.IsPointerOver);
                Assert.True(message.GetVisualDescendants().OfType<MessageActionsBar>().Single().IsEffectivelyVisible);
                Assert.Equal(before, new Rect(bubble.TranslatePoint(default, host.Window)!.Value, bubble.Bounds.Size));
                Assert.Equal(room, new Rect(slot.TranslatePoint(default, host.Window)!.Value, slot.Bounds.Size));
                Assert.Equal(height, message.Bounds.Height);
            }

            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task InANarrowWindow_ARightClickOnABubble_OpensTheMessageMenu(int row)
    {
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync(PhoneRoom.Messages("prose")).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Control message = Rows(host)[row];
            Assert.Empty(message.GetVisualDescendants().OfType<MessageActionsBar>());
            SelectableTextBlock text = message.GetVisualDescendants().OfType<SelectableTextBlock>().First(static t => t.IsEffectivelyVisible && t.Name == "TextHost");
            text.SelectAll();

            RightClick(host, Centre(host, text));

            Flyout menu = Menu(message);
            Assert.True(menu.IsOpen);
            Assert.False(text.ContextFlyout?.IsOpen ?? false);
            Button[] shown = Items(menu);
            Assert.Contains(shown, static b => b.Name == "TouchReplyButton");
            Assert.Contains(shown, static b => b.Name == "TouchShareButton");
            // A mouse keeps the pointer's sizes.
            Assert.True(shown.Single(static b => b.Name == "CopyMessageTextButton").Bounds.Height < 44);
            menu.Hide();
            return Task.CompletedTask;
        }, width: 700).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task EveryItemOfTheMenu_ClosesIt(int row, bool fromBubble)
    {
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync(PhoneRoom.Messages("prose"), compact: fromBubble).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Control message = Rows(host)[row];
            RowPointer.Over(host.Window, message);
            Flyout menu = Menu(message);
            RichMessageTextControl body = message.GetVisualDescendants().OfType<RichMessageTextControl>().Single();
            void Open()
            {
                if (fromBubble)
                {
                    // Where the text is now: the list may still scroll after the first layout.
                    RightClick(host, Centre(host, body));
                }
                else
                {
                    menu.ShowAt(message);
                    host.Pump();
                }

                Assert.True(menu.IsOpen);
            }

            Open();
            int count = Items(menu).Length;
            Assert.True(count >= (fromBubble ? 7 : 4), $"Only {count} items");
            menu.Hide();
            for (int i = 0; i < count; i++)
            {
                host.Pump();
                Open();
                Button item = Items(menu)[i];
                item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                host.Pump();

                Assert.False(menu.IsOpen, $"The menu stayed open after {item.Name ?? item.Content?.ToString()}");
            }

            return Task.CompletedTask;
        }, width: fromBubble ? 360 : 1280).ConfigureAwait(true);
    }

    private static bool MenuIsOpen(Control message)
        => message.GetVisualDescendants().OfType<MessageActionsBar>().Any() && Menu(message).IsOpen;

    private static Flyout Menu(Control message)
        => (Flyout)message.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "MoreButton").Flyout!;

    private static Button[] Items(Flyout menu)
        => [.. ((Control)menu.Content!).GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible)];

    private static void RightClick(ConversationViewHost host, Point at)
    {
        host.Window.MouseDown(at, MouseButton.Right);
        host.Window.MouseUp(at, MouseButton.Right);
        host.Pump();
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
