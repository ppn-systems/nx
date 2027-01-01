// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.MessageActions;

/// <summary>The more menu of a message opens toward the middle of the conversation.</summary>
[Collection("Headless")]
public sealed class MessageActionsMenuPlacementHeadlessTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MoreMenu_OpensToTheInnerSide(bool mine)
    {
        // A wide window and a long body leave room on both sides of the more button, so the popup positioner
        // does not move the menu back by itself.
        ChannelRecallMenuTimelineTests.Harness harness = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(
                ChannelRecallMenuTimelineTests.Own() with { IsMine = mine, IsFromCustomer = !mine, Body = string.Concat(Enumerable.Repeat("Xin chào ", 30)) },
                ChannelKind.ZaloPersonal,
                group: true)
            .ConfigureAwait(true);
        await ConversationViewHost.RunAsync(harness.Vm, host =>
        {
            RowPointer.OverEveryRow(host.Window, host.View);
            MessageActionsBar bar = host.View.GetVisualDescendants().OfType<MessageActionsBar>()
                .Single(static b => b.IsEffectivelyVisible && b.DataContext is MessageEntryViewModel);
            Button more = bar.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "MoreButton");

            // The actions show on hover, as for a mouse user.
            Point centre = more.TranslatePoint(new Point(more.Bounds.Width / 2, more.Bounds.Height / 2), host.Window)!.Value;
            host.Window.MouseMove(centre);
            host.Pump();
            host.Window.MouseDown(centre, MouseButton.Left);
            host.Window.MouseUp(centre, MouseButton.Left);
            host.Pump();

            Control menu = (Control)((Flyout)more.Flyout!).Content!;
            Assert.True(menu.IsEffectivelyVisible);
            (int menuLeft, int menuRight) = Sides(menu);
            (int buttonLeft, int buttonRight) = Sides(more);
            if (mine)
            {
                Assert.InRange(menuRight - buttonRight, -24, 2);
                Assert.True(menuLeft < buttonLeft - 100, $"menu {menuLeft}..{menuRight}, button {buttonLeft}..{buttonRight}");
            }
            else
            {
                Assert.InRange(menuLeft - buttonLeft, -2, 24);
                Assert.True(menuRight > buttonRight + 100, $"menu {menuLeft}..{menuRight}, button {buttonLeft}..{buttonRight}");
            }

            return Task.CompletedTask;
        }, width: 1400).ConfigureAwait(true);
    }

    private static (int Left, int Right) Sides(Control control)
        => (control.PointToScreen(default).X, control.PointToScreen(new Point(control.Bounds.Width, 0)).X);
}
