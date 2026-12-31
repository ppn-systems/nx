// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nx.UI.ViewModels.Workspace.Customers;

namespace Nx.UI.Components.Views.Customers.Book;

/// <summary>The filters of the book of all customers.</summary>
public sealed partial class CustomerBookFilterView : UserControl
{
    /// <summary>Initializes a new <see cref="CustomerBookFilterView"/>.</summary>
    public CustomerBookFilterView()
    {
        this.InitializeComponent();
        this.AddHandler(ToggleButton.IsCheckedChangedEvent, OnBoxChecked);
    }

    // A tag or channel too many is refused while the box is still telling: the box is set again once it has finished.
    private static void OnBoxChecked(object? sender, RoutedEventArgs e)
    {
        if (e.Source is CheckBox { DataContext: CustomerBookChoiceViewModel choice } box)
        {
            Dispatcher.UIThread.Post(() => box.SetCurrentValue(ToggleButton.IsCheckedProperty, choice.IsSelected));
        }
    }
}
