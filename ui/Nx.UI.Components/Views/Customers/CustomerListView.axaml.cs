// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.Components.Views.Customers;

/// <summary>
/// The customers in care. A tap or Enter opens the conversation; a right click, a long press or the menu key offers
/// what can be done with the next task of a row.
/// </summary>
public partial class CustomerListView : UserControl
{
    private ScrollViewer? _scroll;
    private bool _held;

    /// <summary>Creates the view.</summary>
    public CustomerListView()
    {
        this.InitializeComponent();
        CustomerListBox.TemplateApplied += this.OnListTemplateApplied;
        CustomerListBox.AddHandler(PointerPressedEvent, (_, _) => _held = false, RoutingStrategies.Tunnel);
        CustomerListBox.AddHandler(TappedEvent, this.OnTapped);
        CustomerListBox.AddHandler(KeyDownEvent, this.OnListKeyDown, RoutingStrategies.Tunnel);
        CustomerListBox.AddHandler(HoldingEvent, this.OnHolding, RoutingStrategies.Bubble, handledEventsToo: true);
        CustomerListBox.AddHandler(ContextRequestedEvent, this.OnContextRequested);
        this.DataContextChanged += (_, _) => this.FollowScroll();
    }

    /// <summary>The menu last opened for a row.</summary>
    public ContextMenu? RowMenu { get; private set; }

    private static ListBoxItem? ItemOf(object? source)
        => (source as Control)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();

    private void OnListTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        _scroll = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
        this.FollowScroll();
    }

    // The next page is asked for at the end of the list.
    private void FollowScroll()
        => _ = _scroll?.SetValue(ScrollEndBehavior.CommandProperty, (this.DataContext as WorkspaceViewModel)?.Customers.LoadMoreCommand);

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (!_held && ItemOf(e.Source) is { DataContext: CustomerRowViewModel row })
        {
            this.Open(row);
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ItemOf(e.Source) is { DataContext: CustomerRowViewModel row })
        {
            e.Handled = true;
            this.Open(row);
        }
    }

    private void Open(CustomerRowViewModel row)
        => (this.DataContext as WorkspaceViewModel)?.Customers.OpenCommand.Execute(row);

    private void OnHolding(object? sender, HoldingRoutedEventArgs e)
    {
        if (e.HoldingState == HoldingState.Started && this.ShowMenu(ItemOf(e.Source)))
        {
            // The lift of the finger is not a tap that opens the conversation.
            _held = true;
            e.Handled = true;
        }
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
        => e.Handled = this.ShowMenu(ItemOf(e.Source));

    private bool ShowMenu(ListBoxItem? item)
    {
        if (item is not { DataContext: CustomerRowViewModel { HasActions: true } row }
            || this.DataContext is not WorkspaceViewModel workspace)
        {
            return false;
        }

        this.RowMenu?.Close();
        this.RowMenu = new ContextMenu
        {
            ItemsSource = new[]
            {
                new MenuItem { Header = workspace.Customers.DoneText, Command = workspace.Customers.FinishCommand, CommandParameter = row },
                new MenuItem { Header = workspace.Customers.RescheduleText, Command = workspace.Customers.RescheduleCommand, CommandParameter = row },
            },
        };
        this.RowMenu.Open(item);
        return true;
    }
}
