// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Specialized;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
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
    private SmoothWheelScrollBehavior? _smoothScroll;

    /// <summary>Initializes a new <see cref="ConversationTimelineView"/>.</summary>
    public ConversationTimelineView()
    {
        this.InitializeComponent();
        this.ComposerInput.AddHandler(KeyDownEvent, this.OnComposerKeyDown, RoutingStrategies.Tunnel);
        this.ComposerInput.AddHandler(TextBox.PastingFromClipboardEvent, this.OnComposerPastingFromClipboard, RoutingStrategies.Tunnel);
        this.ComposerInput.GotFocus += this.OnComposerGotFocus;
        this.TimelineListBox.TemplateApplied += this.OnTimelineTemplateApplied;
        _smoothScroll = new SmoothWheelScrollBehavior(this.TimelineListBox);
        this.DetachedFromVisualTree += this.OnDetachedFromVisualTree;
        this.AttachedToVisualTree += this.OnAttachedToVisualTree;
        this.DataContextChanged += this.OnDataContextChanged;
    }

    /// <summary>Shows or hides the narrow-viewport back button.</summary>
    public void SetCompactMode(bool isCompact) => this.MobileBackButton.IsVisible = isCompact;

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        => _smoothScroll ??= new SmoothWheelScrollBehavior(this.TimelineListBox);

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _smoothScroll?.Detach();
        _smoothScroll = null;
    }

    private void OnTimelineTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        _scrollViewer?.ScrollChanged -= this.OnTimelineScrollChanged;

        _scrollViewer = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer")
            ?? this.TimelineListBox.FindDescendantOfType<ScrollViewer>();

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
        if (isAtBottom != _attachedVm.IsAtBottom || (isAtBottom && _attachedVm.FloatingNewMessageCount > 0))
        {
            _attachedVm.UpdateScrollAtBottom(isAtBottom);
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_attachedVm is not null)
        {
            _attachedVm.ScrollToBottomRequested -= this.OnScrollToBottomRequested;
            _attachedVm.ScrollToEntryRequested -= this.OnScrollToEntryRequested;
            _attachedVm.FocusComposerRequested -= this.OnFocusComposerRequested;
            _attachedVm.ApplyTextFormatRequested -= this.OnApplyTextFormatRequested;
            _attachedVm.TimelineEntries.CollectionChanged -= this.OnTimelineEntriesChanged;
        }

        _attachedVm = this.DataContext as WorkspaceViewModel;
        if (_attachedVm is not null)
        {
            _attachedVm.ScrollToBottomRequested += this.OnScrollToBottomRequested;
            _attachedVm.ScrollToEntryRequested += this.OnScrollToEntryRequested;
            _attachedVm.FocusComposerRequested += this.OnFocusComposerRequested;
            _attachedVm.ApplyTextFormatRequested += this.OnApplyTextFormatRequested;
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
            _smoothScroll?.Cancel();
            int count = this.TimelineListBox.ItemCount;
            if (count > 0)
            {
                this.TimelineListBox.ScrollIntoView(count - 1);
            }
        }, DispatcherPriority.Background);

    private void OnScrollToEntryRequested(TimelineEntryViewModel entry)
        => Dispatcher.UIThread.Post(() =>
        {
            _smoothScroll?.Cancel();
            this.TimelineListBox.ScrollIntoView(entry);
        }, DispatcherPriority.Background);

    private void OnFocusComposerRequested()
        => Dispatcher.UIThread.Post(() =>
        {
            _ = this.ComposerInput.Focus();
            this.ComposerInput.CaretIndex = this.ComposerInput.Text?.Length ?? 0;
        }, DispatcherPriority.Input);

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

        if (e.Key == Key.X
            && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            && e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            && !ComposerKeyboardBehavior.IsComposing(this.ComposerInput))
        {
            _attachedVm.ToggleFormattingToolbarCommand.Execute(null);
            e.Handled = true;
            return;
        }

        ComposerKeyboardBehavior.HandleComposerKeyDown(
            this.ComposerInput,
            e,
            _attachedVm.SendMessageCommand,
            _attachedVm.CancelQuoteReplyCommand,
            _attachedVm.SendOnEnter);
    }

    private void OnComposerPastingFromClipboard(object? sender, RoutedEventArgs e)
    {
        if (_attachedVm is null)
        {
            return;
        }

        e.Handled = true;
        _ = this.HandleClipboardPasteAsync();
    }

    private async Task HandleClipboardPasteAsync()
    {
        if (_attachedVm is null)
        {
            return;
        }

        bool pastedMedia = await _attachedVm.TryPasteMediaFromClipboardAsync().ConfigureAwait(true);
        if (pastedMedia)
        {
            return;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.Clipboard is null)
        {
            return;
        }

        string? text = await topLevel.Clipboard.TryGetTextAsync().ConfigureAwait(true);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        string current = this.ComposerInput.Text ?? string.Empty;
        int selStart = Math.Clamp(Math.Min(this.ComposerInput.SelectionStart, this.ComposerInput.SelectionEnd), 0, current.Length);
        int selEnd = Math.Clamp(Math.Max(this.ComposerInput.SelectionStart, this.ComposerInput.SelectionEnd), 0, current.Length);

        string updated = string.Concat(current.AsSpan(0, selStart), text, current.AsSpan(selEnd));
        _attachedVm.ComposerText = updated;
        int nextCaret = selStart + text.Length;
        this.ComposerInput.CaretIndex = nextCaret;
        this.ComposerInput.SelectionStart = nextCaret;
        this.ComposerInput.SelectionEnd = nextCaret;
    }

    private void OnApplyTextFormatRequested(string prefix, string suffix, bool isLinePrefix)
    {
        if (_attachedVm is null)
        {
            return;
        }

        string current = this.ComposerInput.Text ?? string.Empty;
        int selStart = Math.Clamp(Math.Min(this.ComposerInput.SelectionStart, this.ComposerInput.SelectionEnd), 0, current.Length);
        int selEnd = Math.Clamp(Math.Max(this.ComposerInput.SelectionStart, this.ComposerInput.SelectionEnd), 0, current.Length);

        string updated;
        int nextCaret;
        if (isLinePrefix)
        {
            int lineStart = current.LastIndexOf('\n', Math.Max(0, selStart - 1));
            int insertAt = lineStart < 0 ? 0 : lineStart + 1;
            updated = string.Concat(current.AsSpan(0, insertAt), prefix, current.AsSpan(insertAt));
            nextCaret = selEnd + prefix.Length;
        }
        else if (selEnd > selStart)
        {
            updated = string.Concat(
                current[..selStart],
                prefix,
                current[selStart..selEnd],
                suffix,
                current[selEnd..]);
            nextCaret = selEnd + prefix.Length + suffix.Length;
        }
        else
        {
            updated = string.Concat(current.AsSpan(0, selStart), prefix, suffix, current.AsSpan(selStart));
            nextCaret = selStart + prefix.Length;
        }

        _attachedVm.ComposerText = updated;
        _ = this.ComposerInput.Focus();
        this.ComposerInput.CaretIndex = nextCaret;
        this.ComposerInput.SelectionStart = nextCaret;
        this.ComposerInput.SelectionEnd = nextCaret;
    }
}
