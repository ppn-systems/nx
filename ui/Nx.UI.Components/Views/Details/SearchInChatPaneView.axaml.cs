// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views.Details;

/// <summary>Search in the open conversation.</summary>
public sealed partial class SearchInChatPaneView : UserControl
{
    /// <summary>Initializes a new <see cref="SearchInChatPaneView"/>.</summary>
    public SearchInChatPaneView()
    {
        this.InitializeComponent();

        // The members are read when the list of senders opens, so that it shows who is in the room by then.
        if (InChatSearchFilters.FindControl<Button>("MediaStorageSenderFilter")?.Flyout is PopupFlyoutBase senders)
        {
            senders.Opening += (_, _) => (this.DataContext as WorkspaceViewModel)?.MessageTimeline.InChatSearch.RefreshSenders();
        }
    }
}
