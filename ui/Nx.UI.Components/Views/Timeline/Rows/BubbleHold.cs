// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nx.UI.Components.Controls.Messages;

namespace Nx.UI.Components.Views.Timeline.Rows;

/// <summary>
/// Without the hover buttons, the bubble itself opens the actions: a finger holds it, a mouse or a pen right-clicks it.
/// </summary>
internal static class BubbleHold
{
    public static void Attach(Control bubble, PointerPart actions)
    {
        IPointer? pressed = null;
        object? pressedFor = null;
        bubble.AddHandler(
            InputElement.PointerPressedEvent,
            (_, e) => (pressed, pressedFor) = (e.Pointer, bubble.DataContext),
            RoutingStrategies.Tunnel);

        // The text of a message handles the hold for its own selection, so a handled one is taken too.
        bubble.AddHandler(
            InputElement.HoldingEvent,
            (_, e) =>
            {
                // A row is reused: a hold that began on another message opens nothing.
                if (e.HoldingState == HoldingState.Started
                    && ReferenceEquals(bubble.DataContext, pressedFor)
                    && ShowMenu(actions, bubble, byFinger: true))
                {
                    // Whatever lay under the finger, a file or a picture, is not opened when it lifts.
                    pressed?.Capture(bubble);
                    e.Handled = true;
                }
            },
            RoutingStrategies.Bubble,
            handledEventsToo: true);

        // Taken on the way down, so that the text's own copy menu does not open over this one. Where the hover buttons
        // show, a right click stays what it was.
        bubble.AddHandler(
            Control.ContextRequestedEvent,
            (sender, e) =>
            {
                // A request of the pointer that went down on another message is dropped; one of the keyboard has no
                // position.
                e.Handled = (e.TryGetPosition(bubble, out _) && pressed is not null && !ReferenceEquals(bubble.DataContext, pressedFor))
                    || (!actions.IsEffectivelyVisible && ShowMenu(actions, bubble, byFinger: pressed?.Type == PointerType.Touch));
            },
            RoutingStrategies.Tunnel);
    }

    // The buttons may not exist yet: nobody hovered this row.
    private static bool ShowMenu(PointerPart actions, Control bubble, bool byFinger)
        => actions.Reach() is MessageActionsBar bar && bar.ShowBubbleMenu(bubble, byFinger);
}
