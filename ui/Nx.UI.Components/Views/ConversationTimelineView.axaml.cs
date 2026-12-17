// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Timeline;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Components.Views;

/// <summary>
/// Conversation timeline, pinned banner, Oversee audit banner, and IME-safe composer view.
/// </summary>
public sealed partial class ConversationTimelineView : UserControl
{
    private WorkspaceViewModel? _attachedVm;
    private ScrollViewer? _scrollViewer;

    /// <summary>Initializes a new <see cref="ConversationTimelineView"/>.</summary>
    public ConversationTimelineView()
    {
        this.InitializeComponent();
        this.ComposerInput.AddHandler(KeyDownEvent, this.OnComposerKeyDown, RoutingStrategies.Tunnel);
        this.ComposerInput.GotFocus += this.OnComposerGotFocus;
        this.TimelineListBox.TemplateApplied += this.OnTimelineTemplateApplied;
        this.DataContextChanged += this.OnDataContextChanged;
    }

    /// <summary>Shows or hides the narrow-viewport back button.</summary>
    public void SetCompactMode(bool isCompact) => this.MobileBackButton.IsVisible = isCompact;

    private void OnTimelineTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        _scrollViewer?.ScrollChanged -= this.OnTimelineScrollChanged;

        _scrollViewer = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer")
            ?? this.TimelineListBox.FindDescendantOfType<ScrollViewer>();

        _scrollViewer?.ScrollChanged += this.OnTimelineScrollChanged;
    }

    private void OnTimelineScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_scrollViewer is null || _attachedVm is null)
        {
            return;
        }

        double maxOffset = Math.Max(0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height);
        bool isAtBottom = maxOffset <= 4 || _scrollViewer.Offset.Y >= maxOffset - 24;
        _attachedVm.UpdateScrollAtBottom(isAtBottom);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_attachedVm is not null)
        {
            _attachedVm.ScrollToBottomRequested -= this.OnScrollToBottomRequested;
            _attachedVm.ScrollToEntryRequested -= this.OnScrollToEntryRequested;
            _attachedVm.TimelineEntries.CollectionChanged -= this.OnTimelineEntriesChanged;
        }

        _attachedVm = this.DataContext as WorkspaceViewModel;
        if (_attachedVm is not null)
        {
            _attachedVm.ScrollToBottomRequested += this.OnScrollToBottomRequested;
            _attachedVm.ScrollToEntryRequested += this.OnScrollToEntryRequested;
            _attachedVm.TimelineEntries.CollectionChanged += this.OnTimelineEntriesChanged;
        }
    }

    private void OnTimelineEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_attachedVm is not null && _attachedVm.IsAtBottom)
        {
            this.OnScrollToBottomRequested();
        }
    }

    private void OnScrollToBottomRequested()
        => Dispatcher.UIThread.Post(() =>
        {
            int count = this.TimelineListBox.ItemCount;
            if (count > 0)
            {
                this.TimelineListBox.ScrollIntoView(count - 1);
            }
        }, DispatcherPriority.Background);

    private void OnScrollToEntryRequested(TimelineEntryViewModel entry)
        => Dispatcher.UIThread.Post(() => this.TimelineListBox.ScrollIntoView(entry), DispatcherPriority.Background);

    private void OnComposerGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (_attachedVm is not null)
        {
            _ = _attachedVm.RefreshClipboardSuggestionAsync();
        }
    }

    private void OnComposerKeyDown(object? sender, KeyEventArgs e)
    {
        if (_attachedVm is null)
        {
            return;
        }

        ComposerKeyboardBehavior.HandleComposerKeyDown(
            this.ComposerInput,
            e,
            _attachedVm.SendMessageCommand,
            _attachedVm.CancelQuoteReplyCommand,
            _attachedVm.SendOnEnter);
    }
}
