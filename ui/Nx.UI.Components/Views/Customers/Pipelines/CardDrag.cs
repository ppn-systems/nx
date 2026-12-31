// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.Components.Views.Customers.Pipelines;

/// <summary>
/// A card dragged with a mouse or a pen from one column of the board to another. Near the left or the right edge of the
/// board the board scrolls, so that a column outside of it can be reached.
/// </summary>
internal sealed class CardDrag
{
    // How far the pointer goes before a press is a drag and no longer a click.
    private const double Start = 6;
    private const double Edge = 48;
    private const double Step = 14;

    private readonly Control _owner;
    private readonly ListBox _list;
    private readonly Func<object, bool> _takes;
    private readonly Action<object, CustomerBoardColumnViewModel> _drop;
    private readonly DispatcherTimer _scroll = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private (object Item, Point At)? _pressed;
    private Control? _over;
    private ScrollViewer? _board;
    private Point _at;
    private bool _dragging;
    private double _speed;

    public CardDrag(Control owner, ListBox list, Func<object, bool> takes, Action<object, CustomerBoardColumnViewModel> drop)
    {
        _owner = owner;
        _list = list;
        _takes = takes;
        _drop = drop;
        list.AddHandler(InputElement.PointerPressedEvent, this.OnPressed, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, this.OnMoved, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerReleasedEvent, this.OnReleased, RoutingStrategies.Tunnel);
        list.PointerCaptureLost += (_, _) => this.End();
        _scroll.Tick += (_, _) => this.Scroll();
    }

    /// <summary>True from a drag until the next press, so that its release is not taken for a tap.</summary>
    public bool Dragged { get; private set; }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        this.Dragged = false;
        _pressed = e.Pointer.Type != PointerType.Touch && e.GetCurrentPoint(_owner).Properties.IsLeftButtonPressed
            && (e.Source as Control)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault() is { DataContext: { } item }
            && _takes(item)
                ? (item, e.GetPosition(_owner))
                : null;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } pressed || TopLevel.GetTopLevel(_owner) is not { } top)
        {
            return;
        }

        if (!_dragging)
        {
            Point moved = e.GetPosition(_owner) - pressed.At;
            if (Math.Abs(moved.X) < Start && Math.Abs(moved.Y) < Start)
            {
                return;
            }

            _dragging = true;
            this.Dragged = true;
            _board = _owner.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault(static s => s.Name == "CustomerBoard");
            e.Pointer.Capture(_list);
            _owner.Cursor = new Cursor(StandardCursorType.DragMove);
        }

        _at = e.GetPosition(top);
        this.Over(this.ColumnAt(_at));
        this.Steer(top);
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        Control? target = _dragging && TopLevel.GetTopLevel(_owner) is { } top ? this.ColumnAt(e.GetPosition(top)) : null;
        (object Item, Point At)? pressed = _pressed;
        bool dragging = _dragging;
        this.End();
        if (dragging)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        if (pressed is { } held && target is not null && !ReferenceEquals(target, _owner) && target.DataContext is CustomerBoardColumnViewModel column)
        {
            _drop(held.Item, column);
        }
    }

    // The column of the board under the pointer, of either kind.
    private Control? ColumnAt(Point point)
        => (TopLevel.GetTopLevel(_owner)?.InputHitTest(point) as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
            .FirstOrDefault(static c => c is CustomerColumnView or CustomerClosedColumnView);

    private static void Mark(Control? column, bool drop)
        => column?.FindControl<Border>("ColumnFrame")?.Classes.Set("drop", drop);

    private void Over(Control? column)
    {
        if (!ReferenceEquals(column, _over))
        {
            Mark(_over, drop: false);
            _over = ReferenceEquals(column, _owner) ? null : column;
            Mark(_over, drop: true);
        }
    }

    private void Steer(TopLevel top)
    {
        _speed = 0;
        if (_board is not null && _board.TranslatePoint(default, top) is { } origin)
        {
            double x = _at.X - origin.X;
            _speed = x < Edge ? -Step : x > _board.Bounds.Width - Edge ? Step : 0;
        }

        if (_speed == 0)
        {
            _scroll.Stop();
        }
        else
        {
            _scroll.Start();
        }
    }

    private void Scroll()
    {
        if (_board is null)
        {
            return;
        }

        double most = Math.Max(0, _board.Extent.Width - _board.Viewport.Width);
        _board.Offset = _board.Offset.WithX(Math.Clamp(_board.Offset.X + _speed, 0, most));
        _board.UpdateLayout();
        this.Over(this.ColumnAt(_at));
    }

    private void End()
    {
        _scroll.Stop();
        this.Over(null);
        _pressed = null;
        _dragging = false;
        _owner.Cursor = null;
    }
}
