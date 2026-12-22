// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Reactive;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.Components.Views;

/// <summary>
/// Conversation timeline, pinned banner, Oversee audit banner, and IME-safe composer view.
/// </summary>
public sealed partial class ConversationTimelineView : UserControl
{
    private WorkspaceViewModel? _attachedVm;
    private ScrollViewer? _scrollViewer;
    private SmoothWheelScrollBehavior? _smoothScroll;
    private IDisposable? _caretSubscription;
    private IDisposable? _textSubscription;
    private IDisposable? _preeditSubscription;
    private ChannelMentionPickerViewModel? _attachedPicker;
    private bool _acceptingMention;
    private bool _committingComposition;

    /// <summary>Initializes a new <see cref="ConversationTimelineView"/>.</summary>
    public ConversationTimelineView()
    {
        this.InitializeComponent();
        ComposerInput.AddHandler(KeyDownEvent, this.OnComposerKeyDown, RoutingStrategies.Tunnel);
        ComposerInput.AddHandler(TextBox.PastingFromClipboardEvent, this.OnComposerPastingFromClipboard, RoutingStrategies.Tunnel);
        ComposerInput.AddHandler(TextInputEvent, this.OnComposerTextInput, RoutingStrategies.Tunnel);
        ComposerInput.GotFocus += this.OnComposerGotFocus;
        ComposerInput.LosingFocus += this.OnComposerLosingFocus;
        ComposerInput.TemplateApplied += this.OnComposerTemplateApplied;
        ChannelMentionList.AddHandler(TappedEvent, this.OnChannelMentionTapped);
        this.SubscribeComposer();
        TimelineListBox.TemplateApplied += this.OnTimelineTemplateApplied;
        _smoothScroll = new SmoothWheelScrollBehavior(TimelineListBox);
        this.DetachedFromVisualTree += this.OnDetachedFromVisualTree;
        this.AttachedToVisualTree += this.OnAttachedToVisualTree;
        this.DataContextChanged += this.OnDataContextChanged;
    }

    /// <summary>Shows or hides the narrow-viewport back button.</summary>
    public void SetCompactMode(bool isCompact) => MobileBackButton.IsVisible = isCompact;

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _smoothScroll ??= new SmoothWheelScrollBehavior(TimelineListBox);
        this.SubscribeComposer();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _smoothScroll?.Detach();
        _smoothScroll = null;
        this.UnsubscribeComposer();
    }

    private void SubscribeComposer()
    {
        _caretSubscription ??= ComposerInput.GetObservable(TextBox.CaretIndexProperty).Subscribe(new AnonymousObserver<int>(_ => this.PushCaret()));
        _textSubscription ??= ComposerInput.GetObservable(TextBox.TextProperty).Subscribe(new AnonymousObserver<string?>(_ => this.PushCaret()));
        this.SubscribePreedit(ComposerInput.FindDescendantOfType<TextPresenter>());
    }

    private void UnsubscribeComposer()
    {
        _caretSubscription?.Dispose();
        _caretSubscription = null;
        _textSubscription?.Dispose();
        _textSubscription = null;
        _preeditSubscription?.Dispose();
        _preeditSubscription = null;
    }

    private void OnComposerTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        _preeditSubscription?.Dispose();
        _preeditSubscription = null;
        this.SubscribePreedit(e.NameScope.Find<TextPresenter>("PART_TextPresenter"));
    }

    private void SubscribePreedit(TextPresenter? presenter)
    {
        if (_preeditSubscription is not null)
        {
            return;
        }

        if (presenter is not null)
        {
            _preeditSubscription = presenter.GetObservable(TextPresenter.PreeditTextProperty).Subscribe(new AnonymousObserver<string?>(_ => this.SyncComposing()));
        }
    }

    private void OnComposerTextInput(object? sender, TextInputEventArgs e) => this.SyncComposing();

    private void PushCaret()
    {
        if (_acceptingMention)
        {
            return;
        }

        this.SyncComposing();
        _attachedVm?.MessageComposer.NotifyComposerCaretMoved(ComposerInput.CaretIndex);
    }

    private void SyncComposing()
    {
        // While Send commits a composition the preedit is cleared before the text is written; the ViewModel
        // keeps the old value until both are done.
        if (_attachedVm is not null && !_committingComposition)
        {
            string preedit = ComposerInput.FindDescendantOfType<TextPresenter>()?.PreeditText ?? string.Empty;
            _attachedVm.MessageComposer.ComposerSelection = preedit.Length > 0 && ComposerInput.SelectionStart != ComposerInput.SelectionEnd
                ? (ComposerInput.SelectionStart, ComposerInput.SelectionEnd)
                : null;
            _attachedVm.MessageComposer.ComposerPreeditText = preedit;
        }

        bool composing = ComposerKeyboardBehavior.IsComposing(ComposerInput);
        if (_attachedVm is not null && _attachedVm.MessageComposer.Autocomplete.ChannelMentionPicker.IsComposing != composing)
        {
            _attachedVm.MessageComposer.Autocomplete.ChannelMentionPicker.IsComposing = composing;
            if (!composing)
            {
                this.PushCaret();
            }
        }
    }

    private void OnPickerStateChanged()
    {
        if (_attachedPicker is null)
        {
            return;
        }

        int index = _attachedPicker.SelectedIndex;
        ChannelMentionList.SelectedIndex = index;
        if (index >= 0)
        {
            ChannelMentionList.ScrollIntoView(index);
        }
    }

    private void OnChannelMentionTapped(object? sender, TappedEventArgs e)
    {
        if (_attachedVm is null || (e.Source as Control)?.DataContext is not ChannelMentionCandidateViewModel row)
        {
            return;
        }

        int index = _attachedVm.MessageComposer.Autocomplete.ChannelMentionPicker.Candidates.IndexOf(row);
        if (index >= 0 && this.AcceptMention(() => _attachedVm.MessageComposer.Autocomplete.TryAcceptChannelMentionAt(index)))
        {
            e.Handled = true;
        }
    }

    private bool AcceptMention(Func<bool> accept)
    {
        if (_attachedVm is null)
        {
            return false;
        }

        _acceptingMention = true;
        try
        {
            if (!accept())
            {
                return false;
            }
        }
        finally
        {
            _acceptingMention = false;
        }

        this.AfterMentionAccepted(_attachedVm.MessageComposer.ComposerCaretIndex);
        return true;
    }

    private void AfterMentionAccepted(int caret)
        => Dispatcher.UIThread.Post(() => ComposerInput.CaretIndex = Math.Clamp(caret, 0, ComposerInput.Text?.Length ?? 0), DispatcherPriority.Input);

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
            _attachedVm.MessageComposer.FocusComposerRequested -= this.OnFocusComposerRequested;
            _attachedVm.MessageComposer.Formatting.ApplyTextFormatRequested -= this.OnApplyTextFormatRequested;
            _attachedVm.MessageTimeline.TimelineEntries.CollectionChanged -= this.OnTimelineEntriesChanged;
        }

        if (_attachedPicker is not null)
        {
            _attachedPicker.PropertyChanged -= this.OnPickerPropertyChanged;
            _attachedPicker.Candidates.CollectionChanged -= this.OnPickerCandidatesChanged;
            _attachedPicker.IsComposing = false;
            _attachedPicker = null;
        }

        _attachedVm?.MessageComposer.ComposerPreeditText = string.Empty;

        _attachedVm = this.DataContext as WorkspaceViewModel;
        if (_attachedVm is not null)
        {
            _attachedPicker = _attachedVm.MessageComposer.Autocomplete.ChannelMentionPicker;
            _attachedPicker.PropertyChanged += this.OnPickerPropertyChanged;
            _attachedPicker.Candidates.CollectionChanged += this.OnPickerCandidatesChanged;
            _attachedVm.MessageTimeline.ScrollToBottomRequested += this.OnScrollToBottomRequested;
            _attachedVm.MessageTimeline.ScrollToEntryRequested += this.OnScrollToEntryRequested;
            _attachedVm.MessageComposer.FocusComposerRequested += this.OnFocusComposerRequested;
            _attachedVm.MessageComposer.Formatting.ApplyTextFormatRequested += this.OnApplyTextFormatRequested;
            _attachedVm.MessageTimeline.TimelineEntries.CollectionChanged += this.OnTimelineEntriesChanged;
        }
    }

    private void OnPickerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChannelMentionPickerViewModel.SelectedIndex))
        {
            this.OnPickerStateChanged();
        }
    }

    private void OnPickerCandidatesChanged(object? sender, NotifyCollectionChangedEventArgs e) => this.OnPickerStateChanged();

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

    private void OnFocusComposerRequested()
        => Dispatcher.UIThread.Post(() =>
        {
            _ = ComposerInput.Focus();
            ComposerInput.CaretIndex = ComposerInput.Text?.Length ?? 0;
        }, DispatcherPriority.Input);

    // Pressing Send must leave focus (and with it the composition and the on-screen keyboard) in the composer.
    // Only pointer presses are cancelled, so the buttons stay reachable with Tab.
    private void OnComposerLosingFocus(object? sender, FocusChangingEventArgs e)
    {
        if (e.NavigationMethod == NavigationMethod.Pointer
            && (ReferenceEquals(e.NewFocusedElement, DesktopSendButton) || ReferenceEquals(e.NewFocusedElement, CompactSendButton)))
        {
            _ = e.TryCancel();
        }
    }

    // Runs before the button's SendMessageCommand.
    private void OnSendClick(object? sender, RoutedEventArgs e)
    {
        _committingComposition = true;
        try
        {
            _ = ComposerKeyboardBehavior.CommitComposition(ComposerInput, this);
        }
        finally
        {
            _committingComposition = false;
        }

        this.SyncComposing();
    }

    private void OnComposerGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (_attachedVm is not null && !_committingComposition)
        {
            _ = _attachedVm.MessageComposer.ClipboardLink.RefreshClipboardSuggestionAsync();
        }
    }

    private void OnComposerKeyDown(object? sender, KeyEventArgs e)
    {
        if (_attachedVm is null)
        {
            return;
        }

        this.SyncComposing();

        if (e.Key == Key.X
            && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            && e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            && !ComposerKeyboardBehavior.IsComposing(ComposerInput))
        {
            _attachedVm.MessageComposer.Formatting.ToggleFormattingToolbarCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (ComposerKeyboardBehavior.TryRouteMentionPickerKey(
            ComposerInput,
            e,
            _attachedVm.MessageComposer.Autocomplete.ChannelMentionPicker,
            () => this.AcceptMention(_attachedVm.MessageComposer.Autocomplete.TryAcceptChannelMention)))
        {
            return;
        }

        ComposerKeyboardBehavior.HandleComposerKeyDown(
            ComposerInput,
            e,
            _attachedVm.MessageComposer.SendMessageCommand,
            _attachedVm.MessageComposer.CancelQuoteReplyCommand,
            _attachedVm.MessageComposer.SendOnEnter);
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

        bool pastedMedia = await _attachedVm.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync().ConfigureAwait(true);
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

        string current = ComposerInput.Text ?? string.Empty;
        int selStart = Math.Clamp(Math.Min(ComposerInput.SelectionStart, ComposerInput.SelectionEnd), 0, current.Length);
        int selEnd = Math.Clamp(Math.Max(ComposerInput.SelectionStart, ComposerInput.SelectionEnd), 0, current.Length);

        string updated = string.Concat(current.AsSpan(0, selStart), text, current.AsSpan(selEnd));
        _attachedVm.MessageComposer.ComposerText = updated;
        int nextCaret = selStart + text.Length;
        ComposerInput.CaretIndex = nextCaret;
        ComposerInput.SelectionStart = nextCaret;
        ComposerInput.SelectionEnd = nextCaret;
    }

    private void OnApplyTextFormatRequested(string prefix, string suffix, bool isLinePrefix)
    {
        if (_attachedVm is null)
        {
            return;
        }

        string current = ComposerInput.Text ?? string.Empty;
        int selStart = Math.Clamp(Math.Min(ComposerInput.SelectionStart, ComposerInput.SelectionEnd), 0, current.Length);
        int selEnd = Math.Clamp(Math.Max(ComposerInput.SelectionStart, ComposerInput.SelectionEnd), 0, current.Length);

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

        _attachedVm.MessageComposer.ComposerText = updated;
        _ = ComposerInput.Focus();
        ComposerInput.CaretIndex = nextCaret;
        ComposerInput.SelectionStart = nextCaret;
        ComposerInput.SelectionEnd = nextCaret;
    }
}
