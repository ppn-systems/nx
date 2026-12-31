// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;

namespace Nx.UI.Components.Views.Filters;

/// <summary>The panel of the customer inbox's filters.</summary>
public sealed partial class InboxFilterPanelView : UserControl
{
    /// <summary>Initializes a new <see cref="InboxFilterPanelView"/>.</summary>
    public InboxFilterPanelView()
    {
        this.InitializeComponent();
        this.AddHandler(ToggleButton.IsCheckedChangedEvent, OnTagChecked);
    }

    // A tag too many is refused while the box is still telling: the box is set again once it has finished.
    private static void OnTagChecked(object? sender, RoutedEventArgs e)
    {
        if (e.Source is CheckBox { DataContext: ConversationLabelOptionViewModel tag } box)
        {
            Dispatcher.UIThread.Post(() => box.SetCurrentValue(ToggleButton.IsCheckedProperty, tag.IsFilterChecked));
        }
    }
}
