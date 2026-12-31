// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Timeline.Dialogs;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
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
    public async Task HoldingABubble_OpensTheSheet_WithWhatAPointerGetsOnHover(int row)
    {
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(PhoneRoom.Messages("prose")), async host =>
        {
            // The bubble is hit only when it is painted, as the application paints it.
            PhoneRoom.AddTheme(host.Window);
            ShowBothRows(host);
            MessageActionSheetView sheet = MountSheet(host);
            Control message = Rows(host)[row];
            Assert.Empty(message.GetVisualDescendants().OfType<MessageActionsBar>());
            MessageActionSheetViewModel state = host.Workspace.MessageTimeline.ActionSheet;

            Point at = Centre(host, message.GetVisualDescendants().OfType<RichMessageTextControl>().Single());
            await HoldAsync(host, at, () => state.IsOpen).ConfigureAwait(true);

            // The finger that opened the sheet has lifted, and the sheet stays.
            Assert.True(state.IsOpen);
            Assert.False(Menu(message).IsOpen);
            MessageEntryViewModel entry = (MessageEntryViewModel)message.DataContext!;
            Assert.Same(entry, state.Entry);
            TextBlock preview = sheet.GetVisualDescendants().OfType<TextBlock>().Single(static t => t.Name == "SheetPreviewText");
            Assert.StartsWith("Chiều nay", preview.Text, StringComparison.Ordinal);

            Button[] shown = Shown(sheet);
            Assert.Contains(shown, static b => b.Name == "TouchReplyButton");
            Assert.Contains(shown, static b => b.Name == "TouchShareButton");
            Assert.Contains(shown, static b => b.Name == "CopyMessageTextButton");
            // The reactions a pointer finds on the bubble: the six of the picker, or the single like.
            if (entry.HasReactionPicker)
            {
                Assert.Equal(entry.ReactionChoices.Select(static c => c.Emoji), shown.Select(static b => b.Content).OfType<string>());
            }
            else
            {
                Assert.Contains(shown, static b => b.Name == "TouchQuickReactButton");
            }

            Assert.All(shown, static b => Assert.True(b.Bounds.Width >= 44 && b.Bounds.Height >= 44, $"{b.Name} is {b.Bounds.Size}"));
            Assert.All(shown.Where(static b => b.Classes.Contains("sheet-row")), static b => Assert.Equal(48, b.Bounds.Height));
            Assert.All(
                sheet.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible),
                static t => Assert.True(t.FontSize >= 12, $"{t.Text} is {t.FontSize}"));
            state.CloseCommand.Execute(null);
            host.Pump();

            // The hover button's menu is the pointer's one, with its own sizes.
            Flyout menu = Menu(message);
            menu.ShowAt(message);
            host.Pump();
            Control content = (Control)menu.Content!;
            Assert.DoesNotContain(content.GetVisualDescendants().OfType<Button>(), static b => b.Name == "TouchReplyButton" && b.IsEffectivelyVisible);
            Button copy = content.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "CopyMessageTextButton");
            Assert.True(copy.Bounds.Height < 44, $"The pointer's menu grew to {copy.Bounds.Height}");
            menu.Hide();
        }, width: 360).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(320)]
    [InlineData(390)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task TheSheet_TellsRecallFromDeleting_FitsTheWindow_AndGoesWithItsMessage(int width)
    {
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(PhoneRoom.Messages("prose")), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            MessageActionSheetView sheet = MountSheet(host);
            MessageEntryViewModel entry = host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
            MessageActionSheetViewModel state = host.Workspace.MessageTimeline.ActionSheet;
            state.Open(entry);
            host.Pump();

            PathIcon Icon(string name) => sheet.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name)
                .GetVisualDescendants().OfType<PathIcon>().Single();
            Assert.NotSame(Icon("SheetRecallButton").Data, Icon("SheetDeleteForMeButton").Data);
            Assert.NotNull(Icon("SheetRecallButton").Data);
            Border panel = sheet.GetVisualDescendants().OfType<Border>().Single(static b => b.Name == "ActionSheet");
            Rect place = new(panel.TranslatePoint(default, host.Window)!.Value, panel.Bounds.Size);
            Assert.True(place.Left >= 0 && place.Right <= width && place.Top >= 0, $"{place}");
            Assert.Equal(host.Window.ClientSize.Height, place.Bottom, 0.5);

            _ = host.Workspace.MessageTimeline.TimelineEntries.Remove(entry);
            Assert.False(state.IsOpen);
            Assert.Null(state.Entry);
            return Task.CompletedTask;
        }, width: width).ConfigureAwait(true);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task OnAWideTouchScreen_HoldingABubble_StillOpensTheMenu_WithTargetsForAFinger()
    {
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(PhoneRoom.Messages("prose"), compact: false), async host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Control message = Rows(host)[0];
            Point at = Centre(host, message.GetVisualDescendants().OfType<RichMessageTextControl>().Single());

            await HoldAsync(host, at, () => MenuIsOpen(message)).ConfigureAwait(true);

            Assert.True(MenuIsOpen(message));
            Assert.False(host.Workspace.MessageTimeline.ActionSheet.IsOpen);
            Button[] shown = Shown((Control)Menu(message).Content!);
            Assert.Contains(shown, static b => b.Name == "TouchReplyButton");
            Assert.All(shown, static b => Assert.True(b.Bounds.Width >= 44 && b.Bounds.Height >= 44, $"{b.Name} is {b.Bounds.Size}"));
            Menu(message).Hide();
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task HoldingAFile_OpensTheSheet_AndNotTheFile()
    {
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(PhoneRoom.Messages("file")), async host =>
        {
            // The bubble is hit only when it is painted, as the application paints it.
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Control message = Rows(host)[0];
            Assert.Empty(message.GetVisualDescendants().OfType<MessageActionsBar>());
            Button openRow = message.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "AttachmentOpenRow");
            int opened = 0;
            openRow.Click += (_, _) => opened++;

            MessageActionSheetViewModel state = host.Workspace.MessageTimeline.ActionSheet;
            await HoldAsync(host, Centre(host, openRow), () => state.IsOpen).ConfigureAwait(true);

            Assert.True(state.IsOpen);
            Assert.Equal(0, opened);
        }, width: 360).ConfigureAwait(true);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task OnADesktop_ThePointerEnteringAMessage_MovesAndResizesNothing()
    {
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(PhoneRoom.Messages("prose"), compact: false), host =>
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
    public async Task InANarrowWindow_ARightClickOnABubble_OpensTheSheet(int row)
    {
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(PhoneRoom.Messages("prose")), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            ShowBothRows(host);
            Control message = Rows(host)[row];
            Assert.Empty(message.GetVisualDescendants().OfType<MessageActionsBar>());
            SelectableTextBlock text = message.GetVisualDescendants().OfType<SelectableTextBlock>().First(static t => t.IsEffectivelyVisible && t.Name == "TextHost");
            text.SelectAll();

            RightClick(host, Centre(host, text));

            Assert.True(host.Workspace.MessageTimeline.ActionSheet.IsOpen);
            Assert.False(Menu(message).IsOpen);
            Assert.False(text.ContextFlyout?.IsOpen ?? false);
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
        // The sheet's items run their commands, so what they ask for has an answer.
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        _ = session.ToggleReactionAsync(default, default, default!)
            .ReturnsForAnyArgs(Task.FromResult<(OpStatus, IReadOnlyList<ReactionSummaryItem>)>((OpStatus.Ok, [])));
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(PhoneRoom.Messages("prose"), compact: fromBubble, session: session), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            ShowBothRows(host);
            MessageActionSheetView? sheet = fromBubble ? MountSheet(host) : null;
            host.Pump();
            Control message = Rows(host)[row];
            RowPointer.Over(host.Window, message);
            Flyout menu = Menu(message);
            MessageActionSheetViewModel state = host.Workspace.MessageTimeline.ActionSheet;
            RichMessageTextControl body = message.GetVisualDescendants().OfType<RichMessageTextControl>().Single();
            bool IsOpen() => sheet is null ? menu.IsOpen : state.IsOpen;
            Button[] Offered() => sheet is null ? Shown((Control)menu.Content!) : Shown(sheet);
            void Close()
            {
                menu.Hide();
                state.CloseCommand.Execute(null);
                // What an item opened does not stay over the next one.
                host.Workspace.MessageTimeline.MessageDetails.CloseCommand.Execute(null);
                host.Workspace.MessageTimeline.MessageActions.CancelCommand.Execute(null);
                host.Pump();
            }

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

                Assert.True(IsOpen());
            }

            Open();
            int count = Offered().Length;
            Assert.True(count >= (fromBubble ? 7 : 4), $"Only {count} items");
            Close();
            for (int i = 0; i < count; i++)
            {
                Open();
                Button item = Offered()[i];
                string name = item.Name ?? item.Content?.ToString() ?? string.Empty;
                item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                host.Pump();

                // Deleting takes the row away, and with it what was opened on it.
                Assert.False(IsOpen(), $"The menu stayed open after {name}");
                Close();
                if (!host.View.GetVisualDescendants().Contains(message) || name == "SheetDeleteForMeButton")
                {
                    break;
                }
            }

            return Task.CompletedTask;
        }, width: fromBubble ? 360 : 1280).ConfigureAwait(true);
    }

    // The workspace hosts the sheet over the conversation; here it is put there the same way.
    private static MessageActionSheetView MountSheet(ConversationViewHost host)
    {
        MessageActionSheetView sheet = new() { DataContext = host.Workspace };
        MessageActionSheetViewModel state = host.Workspace.MessageTimeline.ActionSheet;
        sheet.IsVisible = state.IsOpen;
        state.PropertyChanged += (_, _) => sheet.IsVisible = state.IsOpen;
        host.Window.Content = null;
        host.Window.Content = new Panel { Children = { host.View, sheet } };
        host.Pump();
        return sheet;
    }

    private static Button[] Shown(Control root)
        => [.. root.GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible && b.Name is not "SheetCloseButton"
            && b.FindAncestorOfType<ScrollBar>() is null)];

    private static bool MenuIsOpen(Control message)
        => message.GetVisualDescendants().OfType<MessageActionsBar>().Any() && Menu(message).IsOpen;

    private static Flyout Menu(Control message)
        => (Flyout)message.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "MoreButton").Flyout!;

    private static void RightClick(ConversationViewHost host, Point at)
    {
        host.Window.MouseDown(at, MouseButton.Right);
        host.Window.MouseUp(at, MouseButton.Right);
        host.Pump();
    }

    // Two long messages in the type of a phone are higher than the window, and the list builds only the rows in it.
    private static void ShowBothRows(ConversationViewHost host)
    {
        host.Window.Height = 1400;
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
