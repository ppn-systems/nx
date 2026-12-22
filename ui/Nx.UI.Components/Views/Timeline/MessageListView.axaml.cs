// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>Chronological virtualized message list and the floating new-messages pill; owns the scrolling.</summary>
public sealed partial class MessageListView : UserControl
{
    private WorkspaceViewModel? _attachedVm;
    private ScrollViewer? _scrollViewer;
    private SmoothWheelScrollBehavior? _smoothScroll;

    /// <summary>Initializes a new <see cref="MessageListView"/>.</summary>
    public MessageListView()
    {
        this.InitializeComponent();
        TimelineListBox.TemplateApplied += this.OnTimelineTemplateApplied;
        _smoothScroll = new SmoothWheelScrollBehavior(TimelineListBox);
        this.DetachedFromVisualTree += this.OnDetachedFromVisualTree;
        this.AttachedToVisualTree += this.OnAttachedToVisualTree;
        this.DataContextChanged += this.OnDataContextChanged;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        => _smoothScroll ??= new SmoothWheelScrollBehavior(TimelineListBox);

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _smoothScroll?.Detach();
        _smoothScroll = null;
    }

    private void OnTimelineTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        _scrollViewer?.ScrollChanged -= this.OnTimelineScrollChanged;

        _scrollViewer = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer")
            ?? TimelineListBox.FindDescendantOfType<ScrollViewer>();

        _scrollViewer?.ScrollChanged += this.OnTimelineScrollChanged;
        _smoothScroll?.SetScrollViewer(_scrollViewer);
    }

    private void OnTimelineScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_scrollViewer is null || _attachedVm is null)
        {
            return;
        }

        double maxOffset = Math.Max(0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height);
        bool isAtBottom = maxOffset <= 4 || _scrollViewer.Offset.Y >= maxOffset - 24;
        if (isAtBottom != _attachedVm.MessageTimeline.IsAtBottom || (isAtBottom && _attachedVm.MessageTimeline.FloatingNewMessageCount > 0))
        {
            _attachedVm.MessageTimeline.UpdateScrollAtBottom(isAtBottom);
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_attachedVm is not null)
        {
            _attachedVm.MessageTimeline.ScrollToBottomRequested -= this.OnScrollToBottomRequested;
            _attachedVm.MessageTimeline.ScrollToEntryRequested -= this.OnScrollToEntryRequested;
            _attachedVm.MessageTimeline.TimelineEntries.CollectionChanged -= this.OnTimelineEntriesChanged;
        }

        _attachedVm = this.DataContext as WorkspaceViewModel;
        if (_attachedVm is not null)
        {
            _attachedVm.MessageTimeline.ScrollToBottomRequested += this.OnScrollToBottomRequested;
            _attachedVm.MessageTimeline.ScrollToEntryRequested += this.OnScrollToEntryRequested;
            _attachedVm.MessageTimeline.TimelineEntries.CollectionChanged += this.OnTimelineEntriesChanged;
        }
    }

    private void OnTimelineEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_attachedVm is not null && _attachedVm.MessageTimeline.IsAtBottom)
        {
            this.OnScrollToBottomRequested();
        }
    }

    private void OnScrollToBottomRequested()
        => Dispatcher.UIThread.Post(() =>
        {
            _smoothScroll?.Cancel();
            int count = TimelineListBox.ItemCount;
            if (count > 0)
            {
                TimelineListBox.ScrollIntoView(count - 1);
            }
        }, DispatcherPriority.Background);

    private void OnScrollToEntryRequested(TimelineEntryViewModel entry)
        => Dispatcher.UIThread.Post(() =>
        {
            _smoothScroll?.Cancel();
            TimelineListBox.ScrollIntoView(entry);
        }, DispatcherPriority.Background);
}
