// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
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
using Nx.UI.Components.Views.Filters;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.Components.Views.Customers.Book;

/// <summary>
/// All customers: a table on a computer, two lines a customer on a phone. A tap or Enter opens the record. A table that
/// is too narrow for its columns drops the last purchase, then the tags, then the times bought, then the person.
/// </summary>
public partial class CustomerBookView : UserControl
{
    /// <summary>The narrowest width that shows every column.</summary>
    public const double AllColumnsWidth = 960;

    /// <summary>The narrowest width that shows the tags.</summary>
    public const double TagsWidth = 856;

    /// <summary>The narrowest width that shows the times bought.</summary>
    public const double BoughtWidth = 720;

    /// <summary>The narrowest width that shows the person in charge.</summary>
    public const double PersonWidth = 648;

    /// <summary>Defines the <see cref="IsCompact"/> property.</summary>
    public static readonly DirectProperty<CustomerBookView, bool> IsCompactProperty =
        AvaloniaProperty.RegisterDirect<CustomerBookView, bool>(nameof(IsCompact), static view => view.IsCompact);

    private readonly FilterSheetButton _filterButton;
    private ScrollViewer? _scroll;
    private bool _isCompact;
    private WorkspaceNavigationViewModel? _navigation;

    /// <summary>Creates the view.</summary>
    public CustomerBookView()
    {
        this.InitializeComponent();
        BookRows.TemplateApplied += this.OnListTemplateApplied;
        BookRows.AddHandler(TappedEvent, this.OnTapped);
        BookRows.AddHandler(KeyDownEvent, this.OnListKeyDown, RoutingStrategies.Tunnel);
        _filterButton = new(BookFilterButton, FilterSheetKind.CustomerBook);
        this.DataContextChanged += (_, _) => this.Follow((this.DataContext as WorkspaceViewModel)?.Navigation);
        this.AttachedToVisualTree += (_, _) => this.Follow((this.DataContext as WorkspaceViewModel)?.Navigation);
        this.DetachedFromVisualTree += (_, _) => this.Follow(null);
    }

    /// <summary>Whether a row is the two lines of a phone, and not a line of the table.</summary>
    public bool IsCompact
    {
        get => _isCompact;
        private set => this.SetAndRaise(IsCompactProperty, ref _isCompact, value);
    }

    private CustomerBookViewModel? Book => (this.DataContext as WorkspaceViewModel)?.CustomerBook;

    /// <inheritdoc />
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnSizeChanged(e);
        double width = e.NewSize.Width;
        this.Classes.Set("no-purchase", width < AllColumnsWidth);
        this.Classes.Set("no-tags", width < TagsWidth);
        this.Classes.Set("no-bought", width < BoughtWidth);
        this.Classes.Set("no-person", width < PersonWidth);
    }

    private static CustomerBookRowViewModel? RowOf(object? source)
        => (source as Control)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault()?.DataContext as CustomerBookRowViewModel;

    private void Follow(WorkspaceNavigationViewModel? navigation)
    {
        _navigation?.PropertyChanged -= this.OnNavigationChanged;
        _navigation = navigation;
        _navigation?.PropertyChanged += this.OnNavigationChanged;
        this.ShowLayout();
    }

    private void ShowLayout()
    {
        bool compact = _navigation?.IsCompactLayout ?? false;
        if (compact != this.IsCompact)
        {
            this.KeepTopRow();
            this.IsCompact = compact;
        }

        this.Classes.Set("compact", compact);
        _filterButton.Follow(this.DataContext as WorkspaceViewModel);
    }

    // A row is taller in one layout than in the other: the row at the top of the list stays there.
    private void KeepTopRow()
    {
        if (_scroll is not { Offset.Y: > 0 } scroll)
        {
            return;
        }

        (int Index, double Y) top = BookRows.GetRealizedContainers()
            .Select(row => (Index: BookRows.IndexFromContainer(row), Y: row.TranslatePoint(default, scroll)?.Y ?? double.MaxValue, row.Bounds.Height))
            .Where(static row => row.Y + row.Height > 0)
            .OrderBy(static row => row.Y)
            .Select(static row => (row.Index, row.Y))
            .FirstOrDefault((-1, 0));
        if (top.Index < 0)
        {
            return;
        }

        // Once the rows are laid out anew.
        Dispatcher.UIThread.Post(
            () =>
            {
                BookRows.UpdateLayout();
                if (BookRows.ContainerFromIndex(top.Index) is null)
                {
                    BookRows.ScrollIntoView(top.Index);
                    BookRows.UpdateLayout();
                }

                if (BookRows.ContainerFromIndex(top.Index)?.TranslatePoint(default, scroll) is { } now)
                {
                    scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y + now.Y - top.Y);
                }
            },
            DispatcherPriority.Loaded);
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceNavigationViewModel.IsCompactLayout))
        {
            this.ShowLayout();
        }
    }

    private void OnListTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        ScrollViewer? scroll = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
        _scroll = scroll;

        // The next page is asked for at the end.
        _ = scroll?.SetValue(ScrollEndBehavior.CommandProperty, new RelayCommand(() => this.Book?.LoadMoreCommand.Execute(null)));
        scroll?.ScrollChanged += this.OnListScrolled;
    }

    private void OnListScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta.Y < 0 && sender is ScrollViewer { Offset.Y: <= 0 })
        {
            this.Book?.TopReachedCommand.Execute(null);
        }
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (RowOf(e.Source) is { } row)
        {
            this.Book?.OpenCommand.Execute(row);
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && RowOf(e.Source) is { } row)
        {
            e.Handled = true;
            this.Book?.OpenCommand.Execute(row);
        }
    }
}
