// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.Components.Views.Customers;

/// <summary>
/// The customers of the list, or of one step of the board. A tap or Enter opens the record; a right click, a long press or
/// the menu key offers what can be done. A card of the board also moves by dragging with a mouse or a pen, and by
/// Ctrl with the left or the right arrow.
/// </summary>
public partial class CustomerColumnView : UserControl
{
    // How far the pointer goes before a press is a drag and no longer a click.
    private const double DragStart = 6;

    private ScrollViewer? _scroll;
    private (CustomerRowViewModel Row, Point At)? _pressed;
    private bool _dragging;
    private bool _dragged;
    private CustomerColumnView? _over;

    /// <summary>Creates the view.</summary>
    public CustomerColumnView()
    {
        this.InitializeComponent();
        CardList.TemplateApplied += this.OnListTemplateApplied;
        CardList.AddHandler(TappedEvent, this.OnTapped);
        CardList.AddHandler(KeyDownEvent, this.OnListKeyDown, RoutingStrategies.Tunnel);
        CardList.AddHandler(HoldingEvent, this.OnHolding, RoutingStrategies.Bubble, handledEventsToo: true);
        CardList.AddHandler(ContextRequestedEvent, this.OnContextRequested);
        CardList.AddHandler(PointerPressedEvent, this.OnPressed, RoutingStrategies.Tunnel);
        CardList.AddHandler(PointerMovedEvent, this.OnMoved, RoutingStrategies.Tunnel);
        CardList.AddHandler(PointerReleasedEvent, this.OnReleased, RoutingStrategies.Tunnel);
        CardList.PointerCaptureLost += (_, _) => this.EndDrag();
    }

    /// <summary>True for a column of the board, with its step above the cards.</summary>
    public static readonly StyledProperty<bool> ShowsStepProperty =
        AvaloniaProperty.Register<CustomerColumnView, bool>(nameof(ShowsStep));

    /// <summary>True for a column of the board, with its step above the cards.</summary>
    public bool ShowsStep
    {
        get => this.GetValue(ShowsStepProperty);
        set => this.SetValue(ShowsStepProperty, value);
    }

    /// <summary>The menu last opened for a card.</summary>
    public ContextMenu? RowMenu { get; private set; }

    private WorkspaceViewModel? Workspace => this.FindAncestorOfType<CustomerSectionView>()?.DataContext as WorkspaceViewModel;

    private static ListBoxItem? ItemOf(object? source)
        => (source as Control)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == ShowsStepProperty)
        {
            ColumnHeader.IsVisible = this.ShowsStep;
        }
    }

    private void OnListTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        _scroll = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");

        // The next page of this column is asked for at its end.
        _ = _scroll?.SetValue(
            ScrollEndBehavior.CommandProperty,
            new RelayCommand(() => this.Workspace?.Customers.LoadMoreCommand.Execute(this.DataContext as CustomerColumnViewModel)));
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (!_dragged && ItemOf(e.Source) is { DataContext: CustomerRowViewModel row })
        {
            this.Open(row);
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ItemOf(e.Source) is not { DataContext: CustomerRowViewModel row })
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            this.Open(row);
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.Left or Key.Right && this.Workspace is { } workspace
            && this.DataContext is CustomerColumnViewModel column)
        {
            int at = workspace.Customers.Columns.IndexOf(column);
            int next = e.Key == Key.Left ? at - 1 : at + 1;
            if (at >= 0 && next >= 0 && next < workspace.Customers.Columns.Count)
            {
                e.Handled = true;
                this.Move(row, workspace.Customers.Columns[next]);
            }
        }
    }

    // The focus goes with the card, so that it can be moved on.
    private void Move(CustomerRowViewModel row, CustomerColumnViewModel to)
    {
        if (this.Workspace is not { } workspace || this.FindAncestorOfType<CustomerSectionView>() is not { } section)
        {
            return;
        }

        workspace.Customers.MoveToCommand.Execute(new CustomerMove(row, to.StageId));
        Dispatcher.UIThread.Post(
            () =>
            {
                CustomerColumnView? view = section.GetVisualDescendants().OfType<CustomerColumnView>()
                    .FirstOrDefault(v => ReferenceEquals(v.DataContext, to) && v.IsEffectivelyVisible);
                view?.FocusCard(row);
            },
            DispatcherPriority.Background);
    }

    private void FocusCard(CustomerRowViewModel row)
    {
        CardList.ScrollIntoView(row);
        this.UpdateLayout();
        _ = CardList.ContainerFromItem(row)?.Focus(NavigationMethod.Directional);
    }

    private void Open(CustomerRowViewModel row) => this.Workspace?.Customers.OpenCommand.Execute(row);

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        _dragged = false;
        _pressed = this.ShowsStep && e.Pointer.Type != PointerType.Touch && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && ItemOf(e.Source) is { DataContext: CustomerRowViewModel { HasStep: true } row }
            && this.Workspace is { Customers.CanMove: true }
                ? (row, e.GetPosition(this))
                : null;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } pressed)
        {
            return;
        }

        if (!_dragging)
        {
            Point moved = e.GetPosition(this) - pressed.At;
            if (Math.Abs(moved.X) < DragStart && Math.Abs(moved.Y) < DragStart)
            {
                return;
            }

            _dragging = true;
            _dragged = true;
            e.Pointer.Capture(CardList);
            this.Cursor = new Cursor(StandardCursorType.DragMove);
        }

        this.Over(this.ColumnAt(e));
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        CustomerColumnView? target = _dragging ? this.ColumnAt(e) : null;
        (CustomerRowViewModel Row, Point At)? pressed = _pressed;
        bool dragging = _dragging;
        this.EndDrag();
        if (dragging)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        if (pressed is { } held && target?.DataContext is CustomerColumnViewModel to && !ReferenceEquals(target, this))
        {
            this.Workspace?.Customers.MoveToCommand.Execute(new CustomerMove(held.Row, to.StageId));
        }
    }

    private CustomerColumnView? ColumnAt(PointerEventArgs e)
        => TopLevel.GetTopLevel(this) is { } top
            ? (top.InputHitTest(e.GetPosition(top)) as Visual)?.FindAncestorOfType<CustomerColumnView>(includeSelf: true)
            : null;

    private void Over(CustomerColumnView? column)
    {
        if (!ReferenceEquals(column, _over))
        {
            _over?.ColumnFrame.Classes.Set("drop", value: false);
            _over = ReferenceEquals(column, this) ? null : column;
            _over?.ColumnFrame.Classes.Set("drop", value: true);
        }
    }

    private void EndDrag()
    {
        this.Over(null);
        _pressed = null;
        _dragging = false;
        this.Cursor = null;
    }

    private void OnHolding(object? sender, HoldingRoutedEventArgs e)
    {
        if (e.HoldingState == HoldingState.Started && this.ShowMenu(ItemOf(e.Source)))
        {
            e.Handled = true;
        }
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
        => e.Handled = this.ShowMenu(ItemOf(e.Source));

    private bool ShowMenu(ListBoxItem? item)
    {
        if (item is not { DataContext: CustomerRowViewModel row } || this.Workspace is not { } workspace)
        {
            return false;
        }

        List<MenuItem> entries = [];
        if (row.HasActions)
        {
            entries.Add(new MenuItem { Header = workspace.Customers.DoneText, Command = workspace.Customers.FinishCommand, CommandParameter = row });
            entries.Add(new MenuItem { Header = workspace.Customers.RescheduleText, Command = workspace.Customers.RescheduleCommand, CommandParameter = row });
        }

        if (this.ShowsStep && row.HasStep && workspace.Customers.CanMove)
        {
            entries.AddRange(workspace.Customers.Columns.Where(c => !ReferenceEquals(c, this.DataContext)).Select(c => new MenuItem
            {
                Header = workspace.Customers.MoveToText(c),
                Command = workspace.Customers.MoveToCommand,
                CommandParameter = new CustomerMove(row, c.StageId),
            }));
        }

        if (entries.Count == 0)
        {
            return false;
        }

        this.RowMenu?.Close();
        this.RowMenu = new ContextMenu { ItemsSource = entries };
        this.RowMenu.Open(item);
        return true;
    }
}
