// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Timeline.Polls;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>The body both sides of a conversation share: what a reused row keeps of it, and the colours of each side.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
public sealed class MessageBubbleContentHeadlessTests
{
    [Theory]
    [InlineData("poll", false)]
    [InlineData("poll", true)]
    [InlineData("quote", false)]
    [InlineData("quote", true)]
    [InlineData("file", false)]
    [InlineData("file", true)]
    public async Task ARowThatIsGivenAPlainText_HoldsNothingOfTheMessageBefore(string kind, bool mine)
    {
        ChatMessageItem[] messages = [.. Of(kind, mine), .. Of("prose", mine)];
        messages = [.. messages.Select(static (m, i) => m with { RoomSeq = i + 1 })];

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(messages, compact: false), host =>
        {
            MessageEntryViewModel[] entries = [.. host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            Assert.Equal(2, entries.Length);
            Border row = mine ? new OutgoingMessageRow() : new IncomingMessageRow();
            host.Window.Content = row;

            bool Holds() => row.GetVisualDescendants().Any(static c => c is PollCardView or QuoteReplyCardControl or AttachmentPreviewControl);
            row.DataContext = entries[0];
            host.Pump();
            Assert.True(Holds());

            row.DataContext = entries[1];
            host.Pump();
            Assert.False(Holds());
            host.Window.Content = host.View;
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false, "Nx.TextMuted")]
    [InlineData(true, "Nx.BubbleMineMuted")]
    public async Task TheQuietLinesAndTheTime_TakeTheColourOfTheirSide(bool mine, string key)
    {
        ChatMessageItem message = Of("prose", mine)[0] with { Body = string.Empty, IsRecalled = true, RoomSeq = 1 };

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync([message], compact: false), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            MessageEntryViewModel entry = host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
            Assert.True(host.Window.TryFindResource(key, host.Window.ActualThemeVariant, out object? brush));
            Color expected = ((ISolidColorBrush)brush!).Color;

            TextBlock Line(string text) => host.View.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text == text);

            Assert.Equal(expected, ((ISolidColorBrush)Line(entry.RecalledText).Foreground!).Color);
            Assert.Equal(expected, ((ISolidColorBrush)Line(entry.TimestampText).Foreground!).Color);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task ASecondHeaderOrSecondTicks_TakeThePlaceOfTheFirst()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                MessageBubbleContentView body = new();
                StackPanel line = body.FindControl<StackPanel>("MetaLine")!;
                int parts = body.Children.Count;
                int marks = line.Children.Count;
                Border header = new();
                Border ticks = new();

                body.Header = new Border();
                body.Header = header;
                body.Ticks = new Border();
                body.Ticks = ticks;

                Assert.Equal(parts + 1, body.Children.Count);
                Assert.Same(header, body.Children[0]);
                Assert.Equal(marks + 1, line.Children.Count);
                Assert.Same(ticks, line.Children[^1]);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    // The message of one kind of the phone room, of one side only.
    private static ChatMessageItem[] Of(string kind, bool mine)
        => [PhoneRoom.Messages(kind).First(m => m.IsMine == mine)];
}
