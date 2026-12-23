// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>The lines under a message that was not sent are drawn in the error colour in the list.</summary>
[Collection("Headless")]
public sealed class FailedSendColourHeadlessTests
{
    [Theory]
    [InlineData(MessageDeliveryState.Failed, MessageFailureReason.Throttled, true)]
    [InlineData(MessageDeliveryState.Failed, MessageFailureReason.OutcomeUnknown, false)]
    [InlineData(MessageDeliveryState.NotConfirmed, MessageFailureReason.None, false)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task TheSendLines_AreInTheErrorColour_OnlyWhenTheSendFailed(MessageDeliveryState state, MessageFailureReason reason, bool failed)
    {
        ChatMessageItem message = PhoneRoom.Messages("failed").Single() with { DeliveryState = state, FailureReason = reason };
        WorkspaceViewModel vm = await PhoneRoom.OpenAsync([message]).ConfigureAwait(true);

        await ConversationViewHost.RunAsync(vm, host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            TextBlock[] lines = [.. host.View.GetVisualDescendants().OfType<TextBlock>()
                .Where(static t => t.Classes.Contains("send-line") && t.IsEffectivelyVisible)];
            Assert.NotEmpty(lines);

            Assert.True(host.Window.TryFindResource("Nx.Danger", host.Window.ActualThemeVariant, out object? danger));
            Color error = ((ISolidColorBrush)danger!).Color;
            Assert.All(lines, t => Assert.Equal(failed, ((ISolidColorBrush)t.Foreground!).Color == error));
            return Task.CompletedTask;
        }, width: 360).ConfigureAwait(true);
    }
}
