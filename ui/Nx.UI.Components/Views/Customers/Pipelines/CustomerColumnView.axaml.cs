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
using Nx.UI.Components.Controls.Lists;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.Components.Views.Customers.Pipelines;

/// <summary>
/// The customers of the list, or of one step of the board. A tap or Enter opens the record; a right click, a long press or
/// the menu key offers what can be done. A card of the board also moves by dragging with a mouse or a pen, and by
/// Ctrl with the left or the right arrow.
/// </summary>
public partial class CustomerColumnView : UserControl
{
    private readonly CardDrag _drag;
    private ListBoxItem? _menuRow;
    private ScrollViewer? _scroll;

    /// <summary>Creates the view.</summary>
    public CustomerColumnView()
    {
        this.InitializeComponent();
        CardList.TemplateApplied += this.OnListTemplateApplied;
        CardList.AddHandler(TappedEvent, this.OnTapped);
        CardList.AddHandler(KeyDownEvent, this.OnListKeyDown, RoutingStrategies.Tunnel);
        CardList.AddHandler(HoldingEvent, this.OnHolding, RoutingStrategies.Bubble, handledEventsToo: true);
        CardList.AddHandler(ContextRequestedEvent, this.OnContextRequested);
        CardList.ContainerClearing += this.OnCardCleared;
        _drag = new CardDrag(this, CardList, this.CanDrag, this.Drop);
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

    /// <summary>True where a line above already names the step, so the column does not say it again.</summary>
    public static readonly StyledProperty<bool> HidesHeaderProperty =
        AvaloniaProperty.Register<CustomerColumnView, bool>(nameof(HidesHeader));

    /// <summary>True where a line above already names the step, so the column does not say it again.</summary>
    public bool HidesHeader
    {
        get => this.GetValue(HidesHeaderProperty);
        set => this.SetValue(HidesHeaderProperty, value);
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
        if (change.Property == ShowsStepProperty || change.Property == HidesHeaderProperty)
        {
            ColumnHeader.IsVisible = this.ShowsStep && !this.HidesHeader;
            CardSkeleton.Kind = this.ShowsStep ? SkeletonKind.BoardCards : SkeletonKind.CustomerRows;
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
        if (!_drag.Dragged && ItemOf(e.Source) is { DataContext: CustomerRowViewModel row })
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
            int at = workspace.Customers.BoardColumns.IndexOf(column);
            int next = e.Key == Key.Left ? at - 1 : at + 1;
            if (at >= 0 && next >= 0 && next < workspace.Customers.BoardColumns.Count)
            {
                e.Handled = true;
                this.Move(row, workspace.Customers.BoardColumns[next]);
            }
        }
    }

    // The focus goes with the card, so that it can be moved on. A closing column asks first.
    private void Move(CustomerRowViewModel row, CustomerBoardColumnViewModel to)
    {
        if (this.Workspace is not { } workspace || this.FindAncestorOfType<CustomerSectionView>() is not { } section)
        {
            return;
        }

        if (to is not CustomerColumnViewModel step)
        {
            this.Close(row, to);
            return;
        }

        workspace.Customers.MoveToCommand.Execute(new DealMoveRequest(row, step.StageId));
        Dispatcher.UIThread.Post(
            () =>
            {
                CustomerColumnView? view = section.GetVisualDescendants().OfType<CustomerColumnView>()
                    .FirstOrDefault(v => ReferenceEquals(v.DataContext, to) && v.IsEffectivelyVisible);
                view?.FocusCard(row);
            },
            DispatcherPriority.Background);
    }

    private void Close(CustomerRowViewModel row, CustomerBoardColumnViewModel column)
    {
        if (column is ClosedDealsColumnViewModel closed)
        {
            this.Workspace?.Customers.CloseCardCommand.Execute(new DealCloseRequest(row, closed.Outcome));
        }
    }

    private bool CanDrag(object item)
        => this.ShowsStep && item is CustomerRowViewModel { HasStage: true } && this.Workspace is { Customers.CanMove: true };

    private void Drop(object item, CustomerBoardColumnViewModel column)
    {
        if (item is not CustomerRowViewModel row)
        {
            return;
        }

        if (column is CustomerColumnViewModel step)
        {
            this.Workspace?.Customers.MoveToCommand.Execute(new DealMoveRequest(row, step.StageId));
        }
        else
        {
            this.Close(row, column);
        }
    }

    private void FocusCard(CustomerRowViewModel row)
    {
        CardList.ScrollIntoView(row);
        this.UpdateLayout();
        _ = CardList.ContainerFromItem(row)?.Focus(NavigationMethod.Directional);
    }

    private void Open(CustomerRowViewModel row) => this.Workspace?.Customers.OpenCommand.Execute(row);

    private void OnHolding(object? sender, HoldingRoutedEventArgs e)
    {
        if (e.HoldingState == HoldingState.Started && this.ShowMenu(ItemOf(e.Source)))
        {
            e.Handled = true;
        }
    }

    // A menu is of the card it was opened for, not of the next one its row shows.
    private void OnCardCleared(object? sender, ContainerClearingEventArgs e)
    {
        if (ReferenceEquals(e.Container, _menuRow))
        {
            _menuRow = null;
            this.RowMenu?.Close();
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

        if (this.ShowsStep && row.HasStage && workspace.Customers.CanMove)
        {
            entries.AddRange(workspace.Customers.BoardColumns.Where(c => !ReferenceEquals(c, this.DataContext)).Select(c => new MenuItem
            {
                Header = workspace.Customers.MoveToText(c),
                Command = new RelayCommand(() => this.Move(row, c)),
            }));
            if (workspace.Customers.PipelineTargets(row) is { Count: > 0 } targets)
            {
                entries.Add(new MenuItem
                {
                    Header = workspace.Customers.ChangePipelineText,
                    ItemsSource = targets.Select(t => new MenuItem
                    {
                        Header = PipelineMenus.Text(t.Name),
                        Command = workspace.Customers.MoveToCommand,
                        CommandParameter = new DealMoveRequest(row, t.StageId),
                    }).ToList(),
                });
            }
        }

        if (entries.Count == 0)
        {
            return false;
        }

        this.RowMenu?.Close();
        this.RowMenu = new ContextMenu { ItemsSource = entries };
        _menuRow = item;
        this.RowMenu.Open(item);
        return true;
    }
}
