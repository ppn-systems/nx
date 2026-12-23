// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views.Composer;

/// <summary>Quick-reply library and editor of the desktop composer flyout.</summary>
public sealed partial class QuickReplyFlyoutView : UserControl
{
    /// <summary>Initializes a new <see cref="QuickReplyFlyoutView"/>.</summary>
    public QuickReplyFlyoutView() => this.InitializeComponent();

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Names may have arrived since the list was built.
        (this.DataContext as WorkspaceViewModel)?.MessageComposer.RefreshQuickReplyPreviews();
    }

    private void OnPlaceholderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string token })
        {
            QuickReplyContentBox.SelectedText = token;
            _ = QuickReplyContentBox.Focus();
        }
    }
}
