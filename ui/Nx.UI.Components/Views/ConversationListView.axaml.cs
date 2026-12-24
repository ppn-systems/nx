// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;

namespace Nx.UI.Components.Views;

/// <summary>
/// Sidebar conversation list with Zalo-style search, quick actions, 2-tab filter bar, and label filter flyout.
/// </summary>
public sealed partial class ConversationListView : UserControl
{
    private WorkspaceViewModel? _workspace;
    private ConversationLabelManagerViewModel? _labels;
    private BrowseGroupsModalViewModel? _browse;
    private SmoothWheelScrollBehavior? _smoothScroll;

    /// <summary>Initializes a new <see cref="ConversationListView"/>.</summary>
    public ConversationListView()
    {
        this.InitializeComponent();
        ConversationsListBox.TemplateApplied += this.OnListTemplateApplied;
        _smoothScroll = new SmoothWheelScrollBehavior(ConversationsListBox);
        this.AttachedToVisualTree += this.OnAttachedToVisualTree;
        this.DetachedFromVisualTree += this.OnDetachedFromVisualTree;
        this.DataContextChanged += this.OnDataContextChanged;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        => _smoothScroll ??= new SmoothWheelScrollBehavior(ConversationsListBox);

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _smoothScroll?.Detach();
        _smoothScroll = null;
    }

    private void OnListTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        ScrollViewer? scrollViewer = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer")
            ?? ConversationsListBox.FindDescendantOfType<ScrollViewer>();
        _smoothScroll?.SetScrollViewer(scrollViewer);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _labels?.PropertyChanged -= this.OnLabelsPropertyChanged;

        _workspace = this.DataContext as WorkspaceViewModel;
        _labels = _workspace?.ConversationList.Labels;
        _labels?.PropertyChanged += this.OnLabelsPropertyChanged;

        _browse?.PropertyChanged -= this.OnBrowsePropertyChanged;
        _browse = _workspace?.BrowseGroupsModal;
        _browse?.PropertyChanged += this.OnBrowsePropertyChanged;
    }

    private void OnBrowsePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(BrowseGroupsModalViewModel.IsOpen), StringComparison.Ordinal)
            && _browse?.IsOpen == true)
        {
            MobileListPlusButton.Flyout?.Hide();
        }
    }

    private void OnLabelsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(ConversationLabelManagerViewModel.IsModalOpen), StringComparison.Ordinal)
            && _labels?.IsModalOpen == true)
        {
            LabelsFilterButton.Flyout?.Hide();
            ConversationMoreButton.Flyout?.Hide();
        }
    }
}
