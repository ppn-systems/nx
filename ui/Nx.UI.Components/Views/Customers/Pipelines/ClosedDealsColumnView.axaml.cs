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
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.Components.Views.Customers.Pipelines;

/// <summary>
/// The deals won, or lost, in the last days. A tap or Enter opens the record. A card opens again by dragging it onto a
/// stage, from its menu, or by Ctrl with the left arrow.
/// </summary>
public partial class ClosedDealsColumnView : UserControl
{
    private readonly CardDrag _drag;
    private ListBoxItem? _menuRow;

    /// <summary>Creates the view.</summary>
    public ClosedDealsColumnView()
    {
        this.InitializeComponent();
        CardList.TemplateApplied += this.OnListTemplateApplied;
        CardList.AddHandler(TappedEvent, this.OnTapped);
        CardList.AddHandler(KeyDownEvent, this.OnListKeyDown, RoutingStrategies.Tunnel);
        CardList.AddHandler(HoldingEvent, this.OnHolding, RoutingStrategies.Bubble, handledEventsToo: true);
        CardList.AddHandler(ContextRequestedEvent, this.OnContextRequested);
        CardList.ContainerClearing += this.OnCardCleared;
        _drag = new CardDrag(this, CardList, _ => this.Workspace is { Customers.CanMove: true }, this.Drop);
    }

    /// <summary>True where a line above already names the column and its count; the period is still said.</summary>
    public static readonly StyledProperty<bool> HidesHeaderProperty =
        AvaloniaProperty.Register<ClosedDealsColumnView, bool>(nameof(HidesHeader));

    /// <summary>True where a line above already names the column and its count; the period is still said.</summary>
    public bool HidesHeader
    {
        get => this.GetValue(HidesHeaderProperty);
        set => this.SetValue(HidesHeaderProperty, value);
    }

    /// <summary>The menu last opened for a card.</summary>
    public ContextMenu? CardMenu { get; private set; }

    private WorkspaceViewModel? Workspace => this.FindAncestorOfType<CustomerSectionView>()?.DataContext as WorkspaceViewModel;

    private static ListBoxItem? ItemOf(object? source)
        => (source as Control)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == HidesHeaderProperty)
        {
            ColumnTitle.IsVisible = !this.HidesHeader;
        }
    }

    private void OnListTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        // The next page of this column is asked for at its end.
        _ = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer")?.SetValue(
            ScrollEndBehavior.CommandProperty,
            new RelayCommand(() => this.Workspace?.Customers.LoadMoreCommand.Execute(this.DataContext as ClosedDealsColumnViewModel)));
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (!_drag.Dragged && ItemOf(e.Source) is { DataContext: CustomerDealCardViewModel card })
        {
            this.Workspace?.Customers.OpenCardCommand.Execute(card);
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ItemOf(e.Source) is not { DataContext: CustomerDealCardViewModel card } || this.Workspace is not { } workspace)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            workspace.Customers.OpenCardCommand.Execute(card);
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Left
            && this.DataContext is ClosedDealsColumnViewModel column)
        {
            // Onto the column before: from one outcome to the other there is nothing to do.
            int at = workspace.Customers.BoardColumns.IndexOf(column);
            if (at > 0)
            {
                e.Handled = true;
                this.Drop(card, workspace.Customers.BoardColumns[at - 1]);
            }
        }
    }

    private void Drop(object item, CustomerBoardColumnViewModel column)
    {
        if (item is CustomerDealCardViewModel card && column is CustomerColumnViewModel step)
        {
            this.Workspace?.Customers.ReopenCardCommand.Execute(new DealReopenRequest(card, step.StageId));
        }
    }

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
            this.CardMenu?.Close();
        }
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
        => e.Handled = this.ShowMenu(ItemOf(e.Source));

    private bool ShowMenu(ListBoxItem? item)
    {
        if (item is not { DataContext: CustomerDealCardViewModel card }
            || this.Workspace is not { Customers.CanMove: true } workspace)
        {
            return false;
        }

        List<MenuItem> entries =
        [
            new MenuItem
            {
                Header = workspace.Customers.ReopenText,
                Command = workspace.Customers.ReopenCardCommand,
                CommandParameter = new DealReopenRequest(card, Guid.Empty),
            },
        ];
        entries.AddRange(workspace.Customers.Columns.Select(c => new MenuItem
        {
            Header = workspace.Customers.MoveToText(c),
            Command = workspace.Customers.ReopenCardCommand,
            CommandParameter = new DealReopenRequest(card, c.StageId),
        }));

        this.CardMenu?.Close();
        this.CardMenu = new ContextMenu { ItemsSource = entries };
        _menuRow = item;
        this.CardMenu.Open(item);
        return true;
    }
}
