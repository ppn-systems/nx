// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Views.Timeline.Dialogs;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Timeline.MessageActions;

/// <summary>A failed message looks failed in its details, and the reader count has a row of its own.</summary>
[Collection("Headless")]
public sealed class MessageDetailsDialogHeadlessTests
{
    [Theory]
    [InlineData(MessageDeliveryState.Failed, MessageFailureReason.Throttled, "Nx.Danger", "Nx.Danger")]
    [InlineData(MessageDeliveryState.PartiallySent, MessageFailureReason.Other, "Nx.Danger", "Nx.Danger")]
    [InlineData(MessageDeliveryState.Failed, MessageFailureReason.OutcomeUnknown, "Nx.Link", "Nx.TextSecondary")]
    [InlineData(MessageDeliveryState.Sent, MessageFailureReason.None, "Nx.Link", "Nx.TextSecondary")]
    public async Task StatusAndReason_TakeTheErrorColour_OnlyForAFailure(
        MessageDeliveryState state, MessageFailureReason reason, string statusKey, string reasonKey)
        => await RunAsync((vm, window, dialog) =>
        {
            vm.MessageTimeline.MessageDetails.Show(PhoneRoom.Messages("prose")[^1] with { DeliveryState = state, FailureReason = reason });
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(Colour(window, statusKey), Drawn(Line(dialog, "StatusLine")));
            Assert.Equal(Colour(window, reasonKey), Drawn(Line(dialog, "FailureLine")));
        }).ConfigureAwait(true);

    [Fact]
    public async Task SeenBy_HasItsOwnRow_OnlyWhenThereIsACount()
        => await RunAsync((vm, _, dialog) =>
        {
            vm.MessageTimeline.MessageDetails.Show(PhoneRoom.Messages("prose")[^1]);
            Dispatcher.UIThread.RunJobs();
            Assert.False(Line(dialog, "SeenByLine").IsEffectivelyVisible);

            vm.MessageTimeline.MessageDetails.SeenByText = "Đã xem bởi 3";
            Dispatcher.UIThread.RunJobs();

            Assert.True(Line(dialog, "SeenByLine").IsEffectivelyVisible);
            Assert.Equal("Đã xem bởi 3", Line(dialog, "SeenByLine").Text);
        }).ConfigureAwait(true);

    private static TextBlock Line(MessageDetailsDialogView dialog, string name)
        => dialog.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == name);

    private static Color Drawn(TextBlock line) => ((ISolidColorBrush)line.Foreground!).Color;

    private static Color Colour(Window window, string key)
    {
        Assert.True(window.TryFindResource(key, window.ActualThemeVariant, out object? brush));
        return ((ISolidColorBrush)brush!).Color;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Disposed on the headless session that owns the views.")]
    private static async Task RunAsync(Action<WorkspaceViewModel, Window, MessageDetailsDialogView> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = await PhoneRoom.OpenAsync(PhoneRoom.Messages("prose")).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    MessageDetailsDialogView dialog = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = 360, Height = 700, Content = dialog });
                    PhoneRoom.AddTheme(window);
                    window.Show();
                    try
                    {
                        Dispatcher.UIThread.RunJobs();
                        body(vm, window, dialog);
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
}
