// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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
using Nx.UI.ViewModels.Workspace.Composer.Panels;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;

namespace Nx.UI.Components.Views.Composer;

/// <summary>IME-safe composer input with its inline and Send buttons; owns the text input of the composer.</summary>
public sealed partial class ComposerInputView : UserControl
{
    private WorkspaceViewModel? _attachedVm;
    private IDisposable? _caretSubscription;
    private IDisposable? _textSubscription;
    private IDisposable? _preeditSubscription;
    private ChannelMentionPickerViewModel? _attachedPicker;
    private bool _acceptingMention;
    private bool _committingComposition;

    /// <summary>Initializes a new <see cref="ComposerInputView"/>.</summary>
    public ComposerInputView()
    {
        this.InitializeComponent();
        ComposerInput.AddHandler(KeyDownEvent, this.OnComposerKeyDown, RoutingStrategies.Tunnel);
        ComposerInput.AddHandler(TextBox.PastingFromClipboardEvent, this.OnComposerPastingFromClipboard);
        ComposerInput.AddHandler(TextInputEvent, this.OnComposerTextInput, RoutingStrategies.Tunnel);
        ComposerInput.GotFocus += this.OnComposerGotFocus;
        ComposerInput.LosingFocus += this.OnComposerLosingFocus;
        ComposerInput.TemplateApplied += this.OnComposerTemplateApplied;
        this.SubscribeComposer();
        this.DetachedFromVisualTree += this.OnDetachedFromVisualTree;
        this.AttachedToVisualTree += this.OnAttachedToVisualTree;
        this.DataContextChanged += this.OnDataContextChanged;
    }

    /// <summary>Accepts the mention candidate at <paramref name="index"/> and places the caret after it.</summary>
    public bool TryAcceptChannelMentionAt(int index)
        => this.AcceptMention(() => _attachedVm!.MessageComposer.Autocomplete.TryAcceptChannelMentionAt(index));

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e) => this.SubscribeComposer();

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e) => this.UnsubscribeComposer();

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

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_attachedVm is not null)
        {
            _attachedVm.MessageComposer.FocusComposerRequested -= this.OnFocusComposerRequested;
            _attachedVm.MessageComposer.ComposerClosing -= this.CommitComposition;
            _attachedVm.MessageComposer.Formatting.ApplyTextFormatRequested -= this.OnApplyTextFormatRequested;
            _attachedVm.MessageComposer.TextInsertionStarting -= this.CommitComposition;
            _attachedVm.MessageComposer.TextInsertionRequested -= this.OnTextInsertionRequested;
            _attachedVm.MessageComposer.ConversationRestored -= this.OnConversationRestored;
            _attachedVm.MessageComposer.Panels.PropertyChanged -= this.OnPanelsChanged;
        }

        _attachedPicker?.IsComposing = false;
        _attachedPicker = null;

        _attachedVm?.MessageComposer.ComposerPreeditText = string.Empty;

        _attachedVm = this.DataContext as WorkspaceViewModel;
        if (_attachedVm is not null)
        {
            _attachedPicker = _attachedVm.MessageComposer.Autocomplete.ChannelMentionPicker;
            _attachedVm.MessageComposer.FocusComposerRequested += this.OnFocusComposerRequested;
            _attachedVm.MessageComposer.ComposerClosing += this.CommitComposition;
            _attachedVm.MessageComposer.Formatting.ApplyTextFormatRequested += this.OnApplyTextFormatRequested;
            _attachedVm.MessageComposer.TextInsertionStarting += this.CommitComposition;
            _attachedVm.MessageComposer.TextInsertionRequested += this.OnTextInsertionRequested;
            _attachedVm.MessageComposer.ConversationRestored += this.OnConversationRestored;
            _attachedVm.MessageComposer.Panels.PropertyChanged += this.OnPanelsChanged;
        }
    }

    private void OnFocusComposerRequested()
        => Dispatcher.UIThread.Post(() =>
        {
            _ = ComposerInput.Focus();
            ComposerInput.CaretIndex = ComposerInput.Text?.Length ?? 0;
        }, DispatcherPriority.Input);

    // The selection is collapsed too: what was marked in the other conversation's text means nothing in this one.
    private void OnConversationRestored()
    {
        int end = ComposerInput.Text?.Length ?? 0;
        ComposerInput.CaretIndex = end;
        ComposerInput.SelectionStart = end;
        ComposerInput.SelectionEnd = end;
    }

    // Through the text box's own editing, so the caret ends up behind the text and Undo takes it out again.
    private void OnTextInsertionRequested(ComposerInsertion insertion)
    {
        // Only the input that is on screen takes it, and only once.
        if (insertion.IsHandled || TopLevel.GetTopLevel(this) is null)
        {
            return;
        }

        if (insertion.ReplacesAll)
        {
            ComposerInput.SelectionStart = 0;
            ComposerInput.SelectionEnd = ComposerInput.Text?.Length ?? 0;
        }
        else if (ComposerInput.SelectionStart == ComposerInput.SelectionEnd)
        {
            int caret = ComposerInput.CaretIndex;
            ComposerInput.SelectionStart = caret;
            ComposerInput.SelectionEnd = caret;
        }

        ComposerInput.SelectedText = insertion.Text;
        insertion.IsHandled = true;
        _ = ComposerInput.Focus();
    }

    // A drawer and the on-screen keyboard never stand on top of each other: opening a drawer leaves the text box, which
    // closes the keyboard. The word being composed is made part of the text first.
    private void OnPanelsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ComposerInput.IsFocused && IsDrawerOpen((ComposerPanelsViewModel)sender!))
        {
            this.CommitComposition();
            _ = TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        }
    }

    private static bool IsDrawerOpen(ComposerPanelsViewModel panels)
        => panels.IsMobileStickerPanelVisible || panels.IsMobileToolsPanelVisible || panels.IsMobileQuickRepliesPanelVisible;

    // Pressing Send, a drawer button, the photo button, a reply mode or the way back to the newest message must leave
    // focus (and with it the composition) in the composer. Only pointer presses are cancelled, so the buttons stay
    // reachable with Tab. The last one is the list's, so it is known by its name.
    private void OnComposerLosingFocus(object? sender, FocusChangingEventArgs e)
    {
        if (e.NavigationMethod == NavigationMethod.Pointer
            && (ReferenceEquals(e.NewFocusedElement, DesktopSendButton)
                || ReferenceEquals(e.NewFocusedElement, CompactSendButton)
                || ReferenceEquals(e.NewFocusedElement, MobileStickerButton)
                || ReferenceEquals(e.NewFocusedElement, MobileMoreToolsButton)
                || ReferenceEquals(e.NewFocusedElement, CompactPhotoButton)
                || ReferenceEquals(e.NewFocusedElement, CompactReplyModeCustomer)
                || ReferenceEquals(e.NewFocusedElement, CompactReplyModeNote)
                || e.NewFocusedElement is Button { Name: "BackToNewestButton" }))
        {
            _ = e.TryCancel();
        }
    }

    // Runs before the button's SendMessageCommand.
    private void OnSendClick(object? sender, RoutedEventArgs e) => this.CommitComposition();

    // Before Send, and before the input is removed: the word being composed becomes part of the text.
    private void CommitComposition()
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
            // A tap into the text: the keyboard comes, so the drawer goes.
            _attachedVm.MessageComposer.Panels.CloseAll();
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

    // The event is left unhandled: the text box pastes the text itself (undo history, input clean-up), and only the
    // files or the picture are added here.
    private void OnComposerPastingFromClipboard(object? sender, RoutedEventArgs e)
    {
        if (_attachedVm is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        _ = _attachedVm.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync(() => HasMediaToAttachAsync(clipboard));
    }

    // Files always; a picture only without text, because office selections carry a picture of their text.
    private static async Task<bool> HasMediaToAttachAsync(IClipboard clipboard)
        => await clipboard.TryGetFilesAsync().ConfigureAwait(true) is { Length: > 0 }
            || string.IsNullOrEmpty(await clipboard.TryGetTextAsync().ConfigureAwait(true));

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
