// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>What the frame of a dialog draws from its properties. Its keyboard is that of every dialog.</summary>
[Collection("Headless")]
public sealed class DialogFrameHeadlessTests
{
    [Theory]
    [InlineData(1320, 380)]
    [InlineData(400, 368)]
    public async Task TheScrimCoversTheWindow_AndTheCardIsNoWiderThanAsked(int window, int card)
        => await RunAsync(window, frame => frame.CardMaxWidth = 380, (frame, _) =>
        {
            Border scrim = frame.GetVisualDescendants().OfType<Border>().First();
            Assert.Equal(window, scrim.Bounds.Width);
            Assert.Equal(card, Assert.IsType<Border>(scrim.Child).Bounds.Width);
        }).ConfigureAwait(true);

    [Fact]
    public async Task TheCloseButton_HasTheNameAndTheCommandOfTheFrame()
    {
        RelayCommand close = new(static () => { });
        await RunAsync(
            600,
            frame =>
            {
                frame.Close = close;
                frame.CloseName = "Shut";
            },
            (frame, _) =>
            {
                Button button = Assert.Single(frame.GetVisualDescendants().OfType<Button>());
                Assert.Same(close, button.Command);
                Assert.Equal("Shut", AutomationProperties.GetName(button));
            }).ConfigureAwait(true);
    }

    [Fact]
    public async Task WithoutAFooter_ThereIsNoLineForIt_AndAFooterHasTheDataOfTheView()
    {
        object data = new();
        await RunAsync(600, frame => frame.DataContext = data, (frame, _) =>
        {
            int Lines() => frame.GetVisualDescendants().OfType<Border>()
                .Count(static border => border.BorderThickness == new Thickness(0, 1, 0, 0) && border.IsEffectivelyVisible);

            Assert.Equal(0, Lines());
            TextBlock footer = new();
            frame.Footer = footer;
            HeadlessPump.Run(4);

            Assert.Equal(1, Lines());
            Assert.Same(data, footer.DataContext);
            Assert.True(footer.IsEffectivelyVisible);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ATitleThatIsAControl_IsDrawnInTheTitleRow_AndHasTheDataOfTheView()
    {
        object data = new();
        await RunAsync(600, frame => frame.DataContext = data, (frame, _) =>
        {
            TextBlock title = new() { Text = "Title with an icon" };
            frame.Title = title;
            HeadlessPump.Run(4);

            Assert.Same(data, title.DataContext);
            Assert.True(title.IsEffectivelyVisible);
            Assert.Equal(15, title.FontSize);
            Assert.Equal(FontWeight.SemiBold, title.FontWeight);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ATitleThatIsWords_IsWrittenInTheTitleRow()
        => await RunAsync(600, static _ => { }, static (frame, _) =>
        {
            TextBlock title = Assert.Single(frame.GetVisualDescendants().OfType<TextBlock>());

            Assert.Equal("Title", title.Text);
            Assert.True(title.IsEffectivelyVisible);
            Assert.Equal(15, title.FontSize);
        }).ConfigureAwait(true);

    // The view as it is: what it asks of the frame, which no test of the frame or of the keyboard reads.
    [Fact]
    public async Task TheMuteDialog_KeepsItsWidth_AndItsButtonsUnderALine()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                MuteConversationDialogView view = new();
                Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 600, Content = view });
                window.Themed().Show();
                try
                {
                    HeadlessPump.Run(4);
                    Border scrim = view.GetVisualDescendants().OfType<Border>().First();
                    Assert.Equal(380, Assert.IsType<Border>(scrim.Child).Bounds.Width);
                    Border footer = Assert.Single(
                        view.GetVisualDescendants().OfType<Border>(),
                        static border => border.BorderThickness == new Thickness(0, 1, 0, 0) && border.IsEffectivelyVisible);

                    // Cancel, then the button that confirms.
                    Assert.Equal([false, true], footer.GetVisualDescendants().OfType<Button>().Select(static button => button.Classes.Contains("primary")));
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static async Task RunAsync(int width, Action<DialogFrame> arrange, Action<DialogFrame, Window> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                DialogFrame frame = new() { Title = "Title" };
                arrange(frame);
                Window window = HeadlessWindows.Track(new Window { Width = width, Height = 600, Content = frame });
                window.Themed().Show();
                try
                {
                    HeadlessPump.Run(4);
                    body(frame, window);
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
}
