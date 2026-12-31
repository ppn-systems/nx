// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Threading;

namespace Nx.UI.Components.Views.Customers.Record;

/// <summary>Merges another customer into the open one.</summary>
public sealed partial class CustomerMergeView : UserControl
{
    /// <summary>Initializes a new <see cref="CustomerMergeView"/>.</summary>
    public CustomerMergeView()
    {
        this.InitializeComponent();

        // The panel is also opened from the line under the phone number, further down the pane.
        this.CustomerMergePanel.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && this.CustomerMergePanel.IsVisible)
            {
                Dispatcher.UIThread.Post(this.CustomerMergePanel.BringIntoView, DispatcherPriority.Loaded);
            }
        };
    }
}
