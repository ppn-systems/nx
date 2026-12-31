// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Nx.UI.Components.Views;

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

    private void WatchEdgeSwipe()
    {
        if (!OperatingSystem.IsIOS())
        {
            return;
        }

        this.AddHandler(PointerPressedEvent, this.OnSwipePressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        this.AddHandler(PointerMovedEvent, this.OnSwipeMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnSwipePressed(object? sender, PointerPressedEventArgs e)
        => _swipeStart = e.Pointer.Type == PointerType.Touch ? e.GetPosition(this) : null;

    private void OnSwipeMoved(object? sender, PointerEventArgs e)
    {
        if (_swipeStart is { } start && IsBackSwipe(true, start, e.GetPosition(this)))
        {
            // Once per finger.
            _swipeStart = null;
            _ = this.GoBack();
        }
    }
}
