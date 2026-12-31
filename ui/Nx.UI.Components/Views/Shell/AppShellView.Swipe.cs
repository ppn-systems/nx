// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Nx.UI.Components.Views.Shell;

/// <summary>
/// The swipe from the left edge of an iPhone, which has no Back button: it does what Back does on another phone.
/// </summary>
public sealed partial class AppShellView
{
    private const double SwipeEdge = 20;
    private const double SwipeLength = 60;
    private Point? _swipeStart;

    /// <summary>
    /// Whether a finger that went down at <paramref name="start"/> and is at <paramref name="now"/> asked to go back:
    /// on iOS, from within 20 of the left edge, 60 or more to the right and mainly sideways.
    /// </summary>
    public static bool IsBackSwipe(bool isIos, Point start, Point now)
    {
        double right = now.X - start.X;
        return isIos && start.X <= SwipeEdge && right >= SwipeLength && right >= 2 * Math.Abs(now.Y - start.Y);
    }

    /// <summary>Listens for the swipe; only an iPhone has it.</summary>
    public void WatchEdgeSwipe(bool isIos)
    {
        if (!isIos)
        {
            return;
        }

        this.AddHandler(PointerPressedEvent, this.OnSwipePressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        this.AddHandler(PointerMovedEvent, this.OnSwipeMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnSwipePressed(object? sender, PointerPressedEventArgs e)
        => _swipeStart = e.Pointer.Type == PointerType.Touch && !TakesSidewaysDrag(e.Source as Visual)
            ? e.GetPosition(this)
            : null;

    // A finger in a text box, on a slider or on a line that scrolls sideways moves that, never the page.
    private static bool TakesSidewaysDrag(Visual? source)
    {
        for (Visual? at = source; at is not null; at = at.GetVisualParent())
        {
            if (at is TextBox or Slider
                || (at is ScrollViewer scroller && (scroller.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled
                    || scroller.Extent.Width > scroller.Viewport.Width + 0.5)))
            {
                return true;
            }
        }

        return false;
    }

    private void OnSwipeMoved(object? sender, PointerEventArgs e)
    {
        if (_swipeStart is { } start && IsBackSwipe(isIos: true, start, e.GetPosition(this)))
        {
            // Once per finger.
            _swipeStart = null;
            _ = this.GoBack();
        }
    }
}
