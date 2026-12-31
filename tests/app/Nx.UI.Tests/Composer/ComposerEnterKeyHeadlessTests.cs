// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Timeline;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>Enter in the composer: it sends, or it does nothing; it never writes a line break into the message.</summary>
[Collection("Headless")]
public sealed class ComposerEnterKeyHeadlessTests
{
    /// <summary>Why the composer cannot send.</summary>
    public enum Obstacle
    {
        TooLong,
        OpenPlaceholder,
        Blocked,
    }

    [Theory]
    [InlineData(Obstacle.TooLong)]
    [InlineData(Obstacle.OpenPlaceholder)]
    [InlineData(Obstacle.Blocked)]
    public Task Enter_ThatCannotSend_WritesNoLineBreak(Obstacle obstacle)
        => RunAsync((harness, host) =>
        {
            string text = obstacle switch
            {
                Obstacle.TooLong => new string('a', 20_000),
                Obstacle.OpenPlaceholder => "Chào {{contact.name}}",
                Obstacle.Blocked => "Chào chị",
                _ => throw new ArgumentOutOfRangeException(nameof(obstacle)),
            };
            TextBox input = Type(host, text);
            if (obstacle == Obstacle.Blocked)
            {
                harness.Vm.Room.IsExternalSendUnavailable = true;
                host.Pump();
                _ = input.Focus();
            }

            Enter(host);

            Assert.Equal(text, input.Text);
            Assert.DoesNotContain(harness.Session.ReceivedCalls(), c => c.GetMethodInfo().Name == "SendMessageAsync");
            return Task.CompletedTask;
        });

    [Fact]
    public Task Enter_DuringARunningSend_Sends()
        => RunAsync((harness, host) =>
        {
            TaskCompletionSource<ChatMessageItem> unanswered = new();
            _ = harness.Session.SendMessageAsync(default, default, default!, default, default, default!, default, default!, default)
                .ReturnsForAnyArgs(unanswered.Task);
            TextBox input = Type(host, "một");
            Enter(host);
            Assert.Equal(string.Empty, input.Text);

            _ = Type(host, "hai");
            Enter(host);

            Assert.Equal(string.Empty, input.Text);
            Assert.Equal(
                ["một", "hai"],
                harness.Vm.MessageTimeline.TimelineEntries.OfType<ViewModels.Workspace.Timeline.Rows.MessageEntryViewModel>()
                    .Where(r => r.Message.DeliveryState == MessageDeliveryState.Sending)
                    .Select(r => r.Message.Body));
            return Task.CompletedTask;
        });

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The view host disposes the view model on the headless thread.")]
    private static async Task RunAsync(Func<ChannelRecallMenuTimelineTests.Harness, ConversationViewHost, Task> body)
    {
        ChannelRecallMenuTimelineTests.Harness harness = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal).ConfigureAwait(true);
        GroupConversationComposerTests.ArrangeSend(harness);
        await ConversationViewHost.RunAsync(harness.Vm, host => body(harness, host)).ConfigureAwait(true);
    }

    private static TextBox Type(ConversationViewHost host, string text)
    {
        TextBox input = host.Find<TextBox>("ComposerInput");
        _ = input.Focus();
        input.Text = text;
        input.CaretIndex = text.Length;
        host.Pump();
        return input;
    }

    private static void Enter(ConversationViewHost host)
    {
        host.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        host.Pump();
    }
}
