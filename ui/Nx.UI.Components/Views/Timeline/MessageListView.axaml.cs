// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>Chronological virtualized message list and the button back to the newest; owns the scrolling.</summary>
public sealed partial class MessageListView : UserControl
{
    private WorkspaceViewModel? _attachedVm;
    private ScrollViewer? _scrollViewer;
    private SmoothWheelScrollBehavior? _smoothScroll;
    private bool _keepingPlace;
    private bool _jumping;
    private bool _scrollToEndPending;

    // How close to the oldest row the reader is when the page before it is asked for.
    private const double NearTop = 300;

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
        bool isAtBottom = this.IsScrolledToEnd();
        // While a jump is on its way the layout shows the place left behind, and its scroll is not the reader's:
        // neither says where they are, nor asks for rows that would move the target out of view.
        if (_jumping)
        {
            return;
        }

        // Told on every scroll: the model raises a change only when an answer differs.
        _attachedVm.MessageTimeline.UpdateScrollAtBottom(isAtBottom, this.IsFarFromEnd());

        this.LoadWhatComesNear(e.OffsetDelta.Y, fits: maxOffset <= 4);
    }

    private bool IsScrolledToEnd()
    {
        double maxOffset = Math.Max(0, _scrollViewer!.Extent.Height - _scrollViewer.Viewport.Height);
        return maxOffset <= 4 || _scrollViewer.Offset.Y >= maxOffset - 24;
    }

    // More than one screen of messages below the reader.
    private bool IsFarFromEnd()
        => _scrollViewer!.Extent.Height - _scrollViewer.Offset.Y - _scrollViewer.Viewport.Height > _scrollViewer.Viewport.Height;

    // Reported once the scroll to the target, posted at a higher priority, is done: also when nothing moved.
    private void OnJumpStarted()
    {
        _jumping = true;
        Dispatcher.UIThread.Post(() =>
        {
            TimelineListBox.UpdateLayout();
            _jumping = false;
            if (_scrollViewer is not null && _attachedVm is not null)
            {
                _attachedVm.MessageTimeline.UpdateScrollAtBottom(this.IsScrolledToEnd(), this.IsFarFromEnd());
            }
        }, DispatcherPriority.ContextIdle);
    }

    // A list that fits has nothing to scroll, so it asks by itself; otherwise the reader has to move towards the rows.
    private void LoadWhatComesNear(double moved, bool fits)
    {
        if (_keepingPlace || _scrollViewer is null || _attachedVm is null || TimelineListBox.ItemCount == 0)
        {
            return;
        }

        if (fits || (moved < 0 && _scrollViewer.Offset.Y < NearTop))
        {
            _ = _attachedVm.MessageTimeline.History.LoadNearTopAsync();
        }

        if (moved == 0)
        {
            return;
        }

        foreach (Control container in TimelineListBox.GetRealizedContainers())
        {
            if (container.DataContext is HistoryGapEntryViewModel { CanLoad: true, HasFailed: false } gap
                && this.TopOf(container) is { } top
                && top < _scrollViewer.Viewport.Height
                && top + container.Bounds.Height > 0)
            {
                _ = _attachedVm.MessageTimeline.History.LoadGapAsync(gap, forward: moved > 0);
                return;
            }
        }
    }

    private double? TopOf(Control container)
        => _scrollViewer is null ? null : container.TranslatePoint(default, _scrollViewer)?.Y;

    // Rows come in above or between those on screen: the message the reader looks at stays at the same height.
    private void OnPlaceKeepingRequested(Guid preferred, Action change)
    {
        if (_scrollViewer is null || _attachedVm is null || _attachedVm.MessageTimeline.IsAtBottom)
        {
            change();
            return;
        }

        // The messages in view, top first, the one asked for before them: the first still there afterwards is held.
        List<(Guid MessageId, double Top)> inView = [];
        foreach (Control container in TimelineListBox.GetRealizedContainers())
        {
            if (container.DataContext is ITimelineMessageRow message
                && this.TopOf(container) is { } top
                && top < _scrollViewer.Viewport.Height
                && top + container.Bounds.Height > 0)
            {
                inView.Add((message.MessageId, top));
            }
        }

        inView.Sort((a, b) => (a.MessageId == preferred, b.MessageId == preferred) switch
        {
            (true, false) => -1,
            (false, true) => 1,
            _ => a.Top.CompareTo(b.Top),
        });

        bool gone = false;
        _keepingPlace = true;
        try
        {
            _smoothScroll?.Cancel();
            change();
            HashSet<Guid> shown = [.. _attachedVm.MessageTimeline.TimelineEntries.OfType<ITimelineMessageRow>().Select(static m => m.MessageId)];
            int held = inView.FindIndex(row => shown.Contains(row.MessageId));
            if (held >= 0)
            {
                this.PutBack(inView[held].MessageId, inView[held].Top);
            }

            gone = held < 0 && inView.Count > 0;
        }
        finally
        {
            _keepingPlace = false;
        }

        // Everything the reader saw was older than what is left: the oldest of that is the nearest place, and from
        // there the messages before it load again.
        if (gone)
        {
            _scrollViewer.Offset = _scrollViewer.Offset.WithY(0);
        }
    }

    private void PutBack(Guid anchor, double top)
    {
        int index = 0;
        ObservableRangeList<TimelineEntryViewModel> entries = _attachedVm!.MessageTimeline.TimelineEntries;
        while (index < entries.Count && (entries[index] as ITimelineMessageRow)?.MessageId != anchor)
        {
            index++;
        }

        if (index == entries.Count)
        {
            return;
        }

        TimelineListBox.UpdateLayout();
        // Heights above are estimates until laid out, so the correction is repeated until it holds.
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (TimelineListBox.ContainerFromIndex(index) is not { } container)
            {
                TimelineListBox.ScrollIntoView(index);
                TimelineListBox.UpdateLayout();
                continue;
            }

            if (this.TopOf(container) is not { } now || Math.Abs(now - top) < 0.5)
            {
                return;
            }

            _scrollViewer!.Offset = _scrollViewer.Offset.WithY(_scrollViewer.Offset.Y + now - top);
            TimelineListBox.UpdateLayout();
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_attachedVm is not null)
        {
            _attachedVm.MessageTimeline.ScrollToBottomRequested -= this.OnScrollToBottomRequested;
            _attachedVm.MessageTimeline.ScrollToEntryRequested -= this.OnScrollToEntryRequested;
            _attachedVm.MessageTimeline.PlaceKeepingRequested -= this.OnPlaceKeepingRequested;
            _attachedVm.MessageTimeline.JumpStarted -= this.OnJumpStarted;
            _attachedVm.MessageTimeline.TimelineEntries.CollectionChanged -= this.OnTimelineEntriesChanged;
        }

        _attachedVm = this.DataContext as WorkspaceViewModel;
        if (_attachedVm is not null)
        {
            _attachedVm.MessageTimeline.ScrollToBottomRequested += this.OnScrollToBottomRequested;
            _attachedVm.MessageTimeline.ScrollToEntryRequested += this.OnScrollToEntryRequested;
            _attachedVm.MessageTimeline.PlaceKeepingRequested += this.OnPlaceKeepingRequested;
            _attachedVm.MessageTimeline.JumpStarted += this.OnJumpStarted;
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

    // One scroll for everything that arrived together: each one lays the list out and builds the rows at its end.
    private void OnScrollToBottomRequested()
    {
        if (_scrollToEndPending)
        {
            return;
        }

        _scrollToEndPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _scrollToEndPending = false;
            this.ScrollToEnd();
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// The one way to the end of the list, past its padding. A reader near the end goes there by distance, so that the
    /// rows they look at stay where they are; from further up the last row is brought into view.
    /// </summary>
    internal void ScrollToEnd()
    {
        _smoothScroll?.Cancel();
        int count = TimelineListBox.ItemCount;
        if (count == 0 || _scrollViewer is null)
        {
            return;
        }

        TimelineListBox.UpdateLayout();
        if (!this.IsFarFromEnd())
        {
            this.MoveToEnd();
        }

        TimelineListBox.ScrollIntoView(count - 1);
        this.MoveToEnd();
    }

    // The extent is an estimate until the rows at the end are laid out, so it is asked again.
    private void MoveToEnd()
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            double end = Math.Max(0, _scrollViewer!.Extent.Height - _scrollViewer.Viewport.Height);
            if (Math.Abs(_scrollViewer.Offset.Y - end) < 0.5)
            {
                return;
            }

            _scrollViewer.Offset = _scrollViewer.Offset.WithY(end);
            TimelineListBox.UpdateLayout();
        }
    }

    private void OnScrollToEntryRequested(TimelineEntryViewModel entry)
    {
        // A later "go to the end" has to run after this one, not count as the one already pending.
        _scrollToEndPending = false;
        Dispatcher.UIThread.Post(() =>
        {
            _smoothScroll?.Cancel();
            TimelineListBox.ScrollIntoView(entry);
        }, DispatcherPriority.Background);
    }
}
