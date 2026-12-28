// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>The keyboard of a phone over the real root view.</summary>
[Collection("Headless")]
public sealed class PhoneKeyboardHeadlessTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(48)]
    public Task Composer_EndsWhereTheKeyboardBegins_AndFollowsIt(double bottomBar)
        => PhoneKeyboardScene.RunAsync(s =>
        {
            s.View.Padding = new Thickness(0, 0, 0, bottomBar);
            s.OpenConversation();
            double closed = s.ContentBottom;
            double closedInput = s.InView(s.Input).Bottom;
            Assert.Equal(760 - bottomBar, closed);

            // No gap and nothing covered: the content ends exactly at the keyboard's edge, the text box just above.
            foreach (double height in (double[])[300, 340, 260])
            {
                s.Keyboard(height);
                Assert.Equal(760 - height, s.ContentBottom);
                Assert.Equal(760 - height - (closed - closedInput), s.InView(s.Input).Bottom, 1.0);
            }

            s.Keyboard(0);
            Assert.Equal(closed, s.ContentBottom);
            Assert.Equal(closedInput, s.InView(s.Input).Bottom);
            return Task.CompletedTask;
        });

    [Fact]
    public Task SafeAreaThatArrivesLater_IsNotLiftedTwice()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            s.OpenConversation();
            s.Keyboard(300);

            s.View.Padding = new Thickness(0, 0, 0, 48);
            s.Pump();

            Assert.Equal(460, s.ContentBottom);
            return Task.CompletedTask;
        });

    [Fact]
    public Task AfterARotation_TheOldKeyboardAreaLeavesNoGap()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            s.OpenConversation();
            s.Keyboard(300);

            // Turned on its side before the platform has said anything about the new keyboard.
            s.Window.Width = 760;
            s.Window.Height = 380;
            s.Pump();
            Assert.Equal(380, s.ContentBottom);

            s.Keyboard(200);
            Assert.Equal(180, s.ContentBottom);
            return Task.CompletedTask;
        });

    [Fact]
    public Task SignIn_TheFocusedFieldStaysInView()
        => PhoneKeyboardScene.RunAsync(
            s =>
            {
                s.Shell.ChooseServer.PinnedServer = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = new string('a', 64),
                };
                s.Pump();
                TextBox password = s.View.GetVisualDescendants().OfType<TextBox>()
                    .Last(static box => box.IsEffectivelyVisible);
                _ = password.Focus();
                s.Pump();
                Assert.True(s.InView(password).Bottom > 300, "The field must start below where the keyboard will be.");

                s.Keyboard(340);

                Rect field = s.InView(password);
                Assert.True(field.Top >= 0 && field.Bottom <= 300, $"field {field.Top}-{field.Bottom}");
                return Task.CompletedTask;
            },
            height: 640,
            workspace: false);

    [Fact]
    public Task ReaderAtTheEnd_StaysAtTheEnd_AsTheKeyboardComesAndGoes()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            LongConversation(s);
            ScrollViewer list = List(s);
            AssertAtEnd(s, list, "start");

            s.Keyboard(300);
            AssertAtEnd(s, list, "keyboard open");
            s.Keyboard(340);
            AssertAtEnd(s, list, "keyboard taller");
            s.Keyboard(0);
            AssertAtEnd(s, list, "keyboard closed");
            return Task.CompletedTask;
        });

    [Fact]
    public Task ReaderAtTheEnd_StaysAtTheEnd_AsADrawerComesAndGoes()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            LongConversation(s);
            ScrollViewer list = List(s);
            AssertAtEnd(s, list, "start");

            s.Vm.MessageComposer.Panels.ToggleMobileToolsCommand.Execute(null);
            s.Pump();
            AssertAtEnd(s, list, "drawer open");
            s.Vm.MessageComposer.Panels.CloseAll();
            s.Pump();
            AssertAtEnd(s, list, "drawer closed");
            return Task.CompletedTask;
        });

    [Fact]
    public Task ReaderFurtherUp_KeepsTheirPlace()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            LongConversation(s);
            ScrollViewer list = List(s);
            list.Offset = list.Offset.WithY((list.Extent.Height - list.Viewport.Height) / 2);
            s.Pump();
            Assert.False(s.Vm.MessageTimeline.IsAtBottom);
            (object? Message, double Top) before = TopRow(s, list);

            s.Keyboard(300);
            Assert.Equal(before, TopRow(s, list));
            s.Keyboard(0);
            Assert.Equal(before, TopRow(s, list));
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(PhoneKeyboardScene.Width)]
    [InlineData(1280)]
    public Task ReaderAtTheEnd_StaysAtTheEnd_AsTheWindowItselfGetsLowerAndTallerAgain(int width)
        => PhoneKeyboardScene.RunAsync(
            s =>
            {
                LongConversation(s);
                ScrollViewer list = List(s);
                AssertAtEnd(s, list, "start");

                s.WindowHeight(460);
                AssertAtEnd(s, list, "window lower");
                s.WindowHeight(420);
                AssertAtEnd(s, list, "window lower still");
                s.WindowHeight(760);
                AssertAtEnd(s, list, "window as before");
                return Task.CompletedTask;
            },
            width: width);

    [Fact]
    public Task ReaderFurtherUp_KeepsTheirPlace_AsTheWindowItselfGetsLower()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            LongConversation(s);
            ScrollViewer list = List(s);
            list.Offset = list.Offset.WithY((list.Extent.Height - list.Viewport.Height) / 2);
            s.Pump();
            (object? Message, double Top) before = TopRow(s, list);

            s.WindowHeight(460);
            Assert.Equal(before, TopRow(s, list));
            s.WindowHeight(760);
            Assert.Equal(before, TopRow(s, list));
            return Task.CompletedTask;
        });

    [Fact]
    public Task SignIn_TheFocusedFieldStaysInView_WhenTheWindowItselfGetsLower()
        => PhoneKeyboardScene.RunAsync(
            s =>
            {
                s.Shell.ChooseServer.PinnedServer = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = new string('a', 64),
                };
                s.Pump();
                TextBox password = s.View.GetVisualDescendants().OfType<TextBox>()
                    .Last(static box => box.IsEffectivelyVisible);
                _ = password.Focus();
                s.Pump();
                Assert.True(s.InView(password).Bottom > 300, "The field must start below where the window will end.");

                s.WindowHeight(300);

                Rect field = s.InView(password);
                Assert.True(field.Top >= 0 && field.Bottom <= 300, $"field {field.Top}-{field.Bottom}");
                return Task.CompletedTask;
            },
            height: 640,
            workspace: false);

    [Fact]
    public Task ADialog_TheFocusedFieldStaysInView_WhenTheWindowItselfGetsLower()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            s.Shell.Profile.IsOpen = true;
            s.Shell.Profile.IsEditing = true;
            s.Pump();
            TextBox last = s.View.GetVisualDescendants().OfType<ProfileModalView>().Single()
                .GetVisualDescendants().OfType<TextBox>().Last(static box => box.IsEffectivelyVisible);
            _ = last.Focus();
            s.Pump();
            Assert.True(s.InView(last).Bottom > 380, "The field must start below where the window will end.");

            s.WindowHeight(380);

            Rect field = s.InView(last);
            Assert.True(field.Top >= 0 && field.Bottom <= 380, $"field {field.Top}-{field.Bottom}");
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("MobileStickerButton")]
    [InlineData("MobileMoreToolsButton")]
    public Task ADrawer_ClosesTheKeyboard_AndATapIntoTheTextClosesTheDrawer(string button)
        => PhoneKeyboardScene.RunAsync(s =>
        {
            s.OpenConversation();
            s.Click(s.Input);
            Assert.Same(s.Input, s.Focused);

            s.Click(s.Named<Button>(button));

            // Out of the text box is what closes the keyboard.
            Assert.NotSame(s.Input, s.Focused);
            Assert.True(IsDrawerOpen(s));

            s.Click(s.Input);
            Assert.Same(s.Input, s.Focused);
            Assert.False(IsDrawerOpen(s));
            return Task.CompletedTask;
        });

    // The more-tools button gives way to Send once there is text, so only the sticker button can meet a composition.
    [Fact]
    public Task OpeningADrawer_KeepsTheWordBeingComposed()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            s.OpenConversation();
            s.Click(s.Input);
            s.Input.Text = "Xin ";
            s.Input.CaretIndex = 4;
            s.Pump();
            s.Input.FindDescendantOfType<TextPresenter>()!.PreeditText = "chào";
            s.Pump();

            s.Click(s.Named<Button>("MobileStickerButton"));

            Assert.Equal("Xin chào", s.Input.Text);
            Assert.Equal("Xin chào", s.Vm.MessageComposer.ComposerText);
            Assert.NotSame(s.Input, s.Focused);
            Assert.True(IsDrawerOpen(s));
            return Task.CompletedTask;
        });

    [Fact]
    public Task AnEmojiFromTheDrawer_DoesNotBringTheKeyboardBack()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            s.OpenConversation();
            s.Click(s.Named<Button>("MobileStickerButton"));

            s.Vm.MessageComposer.StickerEmojiPicker.InsertEmojiCommand.Execute("🙂");
            s.Pump();

            Assert.Equal("🙂", s.Input.Text);
            Assert.NotSame(s.Input, s.Focused);
            Assert.True(IsDrawerOpen(s));
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(480)]
    [InlineData(560)]
    public Task OnAShortScreen_TheTextBoxStaysInView_WithAttachmentQuoteAndFormatting(int height)
        => PhoneKeyboardScene.RunAsync(
            async s =>
            {
                s.OpenConversation();
                _ = await s.Vm.MessageComposer.Attachments.TryAttachAsync(
                    static () => Task.FromResult<IReadOnlyList<PickedMediaFile>>(
                        [new PickedMediaFile { FileName = "de-cuong.pdf", ContentType = "application/pdf", Data = [1, 2, 3] }]))
                    .ConfigureAwait(true);
                s.Vm.MessageComposer.ActiveQuoteReply = new QuoteReplyPreview(Guid.CreateVersion7(), "Lan", "Chiều nay họp nhé");
                s.Vm.MessageComposer.Formatting.ToggleFormattingToolbarCommand.Execute(null);
                s.Click(s.Input);

                s.Keyboard(300);

                Rect input = s.InView(s.Input);
                Rect header = s.InView(s.Named<Button>("MobileBackButton"));
                Assert.True(input.Height >= 30, $"height {input.Height}");
                Assert.True(input.Top >= header.Bottom && input.Bottom <= height - 300, $"input {input.Top}-{input.Bottom}");
            },
            height: height);

    [Fact]
    public Task AWideWindow_IsLaidOutAsBefore()
        => PhoneKeyboardScene.RunAsync(
            async s =>
            {
                s.Vm.ConversationList.SelectedConversation = s.Vm.ConversationList.Conversations[0];
                _ = await s.Vm.MessageComposer.Attachments.TryAttachAsync(
                    static () => Task.FromResult<IReadOnlyList<PickedMediaFile>>(
                        [new PickedMediaFile { FileName = "de-cuong.pdf", ContentType = "application/pdf", Data = [1, 2, 3] }]))
                    .ConfigureAwait(true);
                s.Vm.MessageComposer.Formatting.ToggleFormattingToolbarCommand.Execute(null);
                s.Pump();

                // Nothing says there is a keyboard, so the content fills the window and the composer's parts keep their
                // full height, the formatting hint included.
                Assert.Equal(840, s.ContentBottom);
                ScrollViewer above = s.Named<ScrollViewer>("AboveInput");
                ScrollViewer below = s.Named<ScrollViewer>("BelowInput");
                Assert.Equal(above.Extent.Height, above.Bounds.Height);
                Assert.Equal(below.Extent.Height, below.Bounds.Height);
                Assert.Equal(s.Shell.L.ComposerFormatWatermark, s.Input.PlaceholderText);
            },
            width: 1280,
            height: 840);

    [Fact]
    public Task OnAPhone_TheFormattingBarKeepsTheUsualHint_AndDrawsTheItalicLetterInFull()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            s.OpenConversation();
            string? usual = s.Input.PlaceholderText;

            s.Vm.MessageComposer.Formatting.ToggleFormattingToolbarCommand.Execute(null);
            s.Pump();

            Assert.Equal(usual, s.Input.PlaceholderText);
            TextBlock italic = s.View.GetVisualDescendants().OfType<TextBlock>()
                .Single(static block => block is { Text: "I", FontStyle: FontStyle.Italic, IsEffectivelyVisible: true });
            // The slanted stroke reaches past the advance of the letter.
            Assert.True(italic.Bounds.Width - italic.TextLayout.Width >= 3, $"{italic.Bounds.Width} / {italic.TextLayout.Width}");

            // The layout turning wide brings the hint about the keys back.
            s.Window.Width = 1100;
            s.Pump();
            Assert.Equal(s.Shell.L.ComposerFormatWatermark, s.Input.PlaceholderText);
            return Task.CompletedTask;
        });

    [Fact]
    public Task InADirectChat_TheLabelIconStandsAtTheLeftEdgeOfTheName()
        => PhoneKeyboardScene.RunAsync(s =>
        {
            s.Vm.BackToConversationListCommand.Execute(null);
            s.Vm.ConversationList.SelectedConversation = s.Vm.ConversationList.Conversations.First(
                c => c.Kind == ConversationKind.Direct);
            s.Pump();
            s.Vm.Room.ActiveRoomSubtitle = string.Empty;
            s.Pump();

            Button tag = s.View.GetVisualDescendants().OfType<Button>().Single(
                b => b.IsEffectivelyVisible && b.Flyout is not null
                    && Avalonia.Automation.AutomationProperties.GetName(b) == s.Shell.L.HeaderLabelTagTooltip);
            TextBlock title = s.View.GetVisualDescendants().OfType<TextBlock>().First(
                t => t.IsEffectivelyVisible && t.Text == s.Vm.Room.ActiveRoomTitle && t.FontSize == 15);
            Assert.Equal(s.InView(title).Left, s.InView(tag).Left);
            Assert.DoesNotContain(
                s.View.GetVisualDescendants().OfType<ChannelLogoControl>(),
                logo => logo.IsEffectivelyVisible && logo.Bounds.Width > 0 && s.InView(logo).Top > s.InView(title).Top
                    && s.InView(logo).Top < 58);
            return Task.CompletedTask;
        });

    private static void LongConversation(PhoneKeyboardScene s)
    {
        s.OpenConversation();
        for (int i = 0; i < 30; i++)
        {
            s.Vm.MessageComposer.ComposerText = $"Tin nhắn số {i}";
            s.Vm.MessageComposer.SendMessageCommand.Execute(null);
            s.Pump();
        }
    }

    private static ScrollViewer List(PhoneKeyboardScene s)
        => s.Named<ListBox>("TimelineListBox").FindDescendantOfType<ScrollViewer>()!;

    private static void AssertAtEnd(PhoneKeyboardScene s, ScrollViewer list, string step)
    {
        Assert.True(list.Extent.Height > list.Viewport.Height, $"{step}: nothing to scroll");
        Assert.True(
            list.Offset.Y >= list.Extent.Height - list.Viewport.Height - 24,
            $"{step}: {list.Offset.Y} of {list.Extent.Height - list.Viewport.Height}");
        Assert.True(s.Vm.MessageTimeline.IsAtBottom, step);
    }

    private static (object? Message, double Top) TopRow(PhoneKeyboardScene s, ScrollViewer list)
    {
        ListBox box = s.Named<ListBox>("TimelineListBox");
        return box.GetRealizedContainers()
            .Select(row => (row.DataContext, Top: Math.Round(row.TranslatePoint(default, list)!.Value.Y)))
            .Where(static row => row.Top >= 0)
            .OrderBy(static row => row.Top)
            .First();
    }

    private static bool IsDrawerOpen(PhoneKeyboardScene s)
        => s.Vm.MessageComposer.Panels.IsMobileStickerPanelVisible || s.Vm.MessageComposer.Panels.IsMobileToolsPanelVisible;
}
