// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Threading;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views.Customers.Pipelines;

/// <summary>The amount or the reason a board asks for, and after "not now" the reminder of the care card.</summary>
public partial class CustomerCloseDealView : UserControl
{
    /// <summary>Creates the view.</summary>
    public CustomerCloseDealView()
    {
        this.InitializeComponent();
        AmountBoxBehavior.Attach(this.CloseAmountBox, () => (this.DataContext as WorkspaceViewModel)?.Customers.Closing.RefuseAmount());

        // A picked suggestion goes back to its field, with the caret behind it.
        this.CloseSuggestions.AddHandler(Button.ClickEvent, (_, _) => Dispatcher.UIThread.Post(
            () =>
            {
                _ = this.CloseAmountBox.Focus();
                this.CloseAmountBox.CaretIndex = this.CloseAmountBox.Text?.Length ?? 0;
            },
            DispatcherPriority.Loaded));
    }
}
