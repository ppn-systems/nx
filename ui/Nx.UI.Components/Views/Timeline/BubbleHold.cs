// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>A finger has no hover: holding a bubble opens the actions a pointer reaches by hovering.</summary>
internal static class BubbleHold
{
    public static void Attach(Control bubble, MessageActionsBar actions)
    {
        IPointer? pressed = null;
        bubble.AddHandler(InputElement.PointerPressedEvent, (_, e) => pressed = e.Pointer, RoutingStrategies.Tunnel);

        // The text of a message handles the hold for its own selection, so a handled one is taken too.
        bubble.AddHandler(
            InputElement.HoldingEvent,
            (_, e) =>
            {
                if (e.HoldingState == HoldingState.Started && actions.ShowTouchMenu(bubble))
                {
                    // Whatever lay under the finger, a file or a picture, is not opened when it lifts.
                    pressed?.Capture(bubble);
                    e.Handled = true;
                }
            },
            RoutingStrategies.Bubble,
            handledEventsToo: true);
    }
}
