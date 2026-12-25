// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Composer;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>The composer box, the availability choices, italic lines and the last message of a customer conversation.</summary>
[Collection("Headless")]
public sealed class CustomerRowsStyleHeadlessTests
{
    [Theory]
    [InlineData("[chat.photo]", "Không tải được ảnh — xem trên điện thoại", "Image could not be loaded — see it on the phone")]
    [InlineData("[chat.gif]", "Không tải được ảnh — xem trên điện thoại", "Image could not be loaded — see it on the phone")]
    [InlineData("[chat.video.msg]", "Không tải được video — xem trên điện thoại", "Video could not be loaded — see it on the phone")]
    [InlineData("[share.file]", "Không tải được tệp — xem trên điện thoại", "File could not be loaded — see it on the phone")]
    [InlineData("[chat.voice]", "Không tải được tin nhắn thoại — xem trên điện thoại", "Voice message could not be loaded — hear it on the phone")]
    public void TheListAndTheRow_SayWhatAConnectorTokenMeans(string token, string vietnamese, string english)
    {
        foreach (AppLocale locale in new[] { AppLocale.Vietnamese, AppLocale.English })
        {
            LocalizationService loc = new() { Locale = locale };
            ConversationRoomItem room = OmnichannelRoom(token, loc);

            string listed = room.LastMessagePreview;

            string expected = locale == AppLocale.Vietnamese ? vietnamese : english;
            Assert.Equal(expected, listed);

            // The model keeps the provider's text.
            ChatMessageItem message = CustomerRowsScene.Map(room, 1, token, MessageDirection.Inbound, loc: loc);
            Assert.Equal(token, message.Body);
            Assert.Equal(listed, Nx.UI.Core.Text.MessageBodyDisplay.Resolve(message.Body, room.ExternalChannel, loc));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheComposerBox_HasNoFrameOrFill_AndTheBarShowsFocus(bool dark)
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan");
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(room, []).ConfigureAwait(true);

        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                await using (scene.Workspace.ConfigureAwait(true))
                {
                    ComposerInputView view = new() { DataContext = scene.Workspace };
                    Button elsewhere = new() { Content = "x" };
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 600,
                        Height = 400,
                        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
                        Content = new StackPanel { Children = { view, elsewhere } },
                    });
                    Style(window);
                    window.Show();
                    try
                    {
                        Pump(window);
                        TextBox input = view.GetVisualDescendants().OfType<TextBox>().Single(static t => t.Name == "ComposerInput");
                        Border frame = input.GetVisualDescendants().OfType<Border>().Single(static b => b.Name == "PART_BorderElement");
                        Border bar = view.GetVisualDescendants().OfType<Border>().Single(static b => b.Name == "ComposerBar");

                        void Bare()
                        {
                            Pump(window);
                            Assert.Equal(Colors.Transparent, Assert.IsType<ISolidColorBrush>(frame.Background, exactMatch: false).Color);
                            Assert.Equal(Colors.Transparent, Assert.IsType<ISolidColorBrush>(frame.BorderBrush, exactMatch: false).Color);
                            Assert.Equal(default, frame.BorderThickness);
                        }

                        _ = elsewhere.Focus();
                        Bare();
                        Assert.Equal(Colors.Transparent, Assert.IsType<ISolidColorBrush>(bar.BorderBrush, exactMatch: false).Color);

                        ((IPseudoClasses)input.Classes).Set(":pointerover", true);
                        Bare();
                        ((IPseudoClasses)input.Classes).Set(":pointerover", false);

                        _ = input.Focus();
                        Assert.True(input.IsFocused);
                        Bare();
                        Assert.True(window.TryFindResource("Nx.Accent", window.ActualThemeVariant, out object? accent));
                        Assert.Equal(
                            Assert.IsType<ISolidColorBrush>(accent, exactMatch: false).Color,
                            Assert.IsType<ISolidColorBrush>(bar.BorderBrush, exactMatch: false).Color);

                        input.IsEnabled = false;
                        Bare();
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public async Task EachAvailabilityChoice_KeepsItsTextBesideItsCircle(AppLocale locale)
    {
        LocalizationService loc = new() { Locale = locale };
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan", loc: loc);
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(room, [], localization: loc).ConfigureAwait(true);

        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                await using (scene.Workspace.ConfigureAwait(true))
                {
                    AgentAvailabilityPanelView view = new() { DataContext = scene.Workspace };
                    // The width of the conversation list.
                    Window window = HeadlessWindows.Track(new Window { Width = 316, Height = 600, Content = view });
                    Style(window);
                    window.Show();
                    try
                    {
                        view.GetVisualDescendants().OfType<Border>().First(static b => b.Name == "PanelBorder").IsVisible = true;
                        Pump(window);
                        RadioButton[] choices = [.. view.GetVisualDescendants().OfType<RadioButton>()];
                        Assert.Equal(2, choices.Length);
                        foreach (RadioButton choice in choices)
                        {
                            Ellipse circle = choice.GetVisualDescendants().OfType<Ellipse>().First(static e => e.Name == "OuterEllipse");
                            TextBlock text = choice.GetVisualDescendants().OfType<ContentPresenter>().First()
                                .GetVisualDescendants().OfType<TextBlock>().Single();
                            double circleEnd = circle.TranslatePoint(new Point(circle.Bounds.Width, 0), choice)!.Value.X;
                            double textStart = text.TranslatePoint(default, choice)!.Value.X;
                            Assert.Equal(8, textStart - circleEnd, 0.5);
                            text.Measure(Size.Infinity);
                            Assert.True(textStart + text.DesiredSize.Width <= choice.Bounds.Width + 0.5, $"{text.Text} is cut.");
                        }
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(MessageDirection.Inbound, 390)]
    [InlineData(MessageDirection.Outbound, 390)]
    [InlineData(MessageDirection.Inbound, 900)]
    [InlineData(MessageDirection.Outbound, 900)]
    public async Task AnItalicLine_IsWholeInItsBubble(MessageDirection direction, int width)
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan");
        ChatMessageItem recalled = CustomerRowsScene.Map(room, 1, "x", direction) with { IsRecalled = true };
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(room, [recalled]).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(scene.Workspace, host =>
        {
            Style(host.Window);
            host.Pump();
            TextBlock line = host.View.GetVisualDescendants().OfType<TextBlock>()
                .Single(static t => t.FontStyle == FontStyle.Italic && t.IsEffectivelyVisible && t.Classes.Contains("italic-line"));
            Assert.Equal(new Thickness(0, 0, 4, 0), line.Padding);
            Assert.Equal(TextWrapping.Wrap, line.TextWrapping);
            Border bubble = line.FindAncestorOfType<Border>()!;
            double end = line.TranslatePoint(new Point(line.Bounds.Width, 0), bubble)!.Value.X;
            Assert.True(end <= bubble.Bounds.Width, $"{line.Text} ends at {end} of {bubble.Bounds.Width}.");
            return Task.CompletedTask;
        }, width).ConfigureAwait(true);
    }

    [Fact]
    public async Task TheLineNamingAPhoneMessage_IsWholeAtPhoneWidth()
    {
        ConversationRoomItem room = CustomerRowsScene.Customer("Khách Lan");
        CustomerRowsScene scene = await CustomerRowsScene.OpenAsync(
            room, [CustomerRowsScene.Map(room, 1, "Lịch học.", MessageDirection.Outbound)]).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(scene.Workspace, host =>
        {
            Style(host.Window);
            host.Pump();
            TextBlock name = host.Find<TextBlock>("SenderNameLine");
            Assert.DoesNotContain(name.TextLayout.TextLines, static line => line.HasCollapsed);
            return Task.CompletedTask;
        }, width: 320).ConfigureAwait(true);
    }

    private static ConversationRoomItem OmnichannelRoom(string preview, LocalizationService loc)
        => Nx.Shell.Services.Omnichannel.OmnichannelModelMapper.MapConversation(
            CustomerRowsScene.Conversation("Khách Lan", preview: preview),
            new System.Collections.Generic.Dictionary<Guid, string>(),
            loc,
            sendUnavailable: false);

    // What the shell merges over the Fluent theme.
    private static void Style(Window window)
    {
        Uri theme = new("avares://Nx.UI.Components/Themes/ThemeResources.axaml");
        window.Resources.MergedDictionaries.Add(new ResourceInclude(theme) { Source = theme });
        Uri styles = new("avares://Nx.UI.Components/Themes/ControlStyles.axaml");
        window.Styles.Add(new StyleInclude(styles) { Source = styles });
    }

    private static void Pump(Window window)
    {
        for (int i = 0; i < 8; i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }

        window.UpdateLayout();
    }
}
