// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Text.MessageText;

namespace Nx.UI.ViewModels.Workspace.Composer.Suggestions;

/// <summary>Offers the link on the clipboard above the composer, until it is inserted or dismissed.</summary>
public sealed partial class ClipboardLinkSuggestionViewModel : ObservableObject
{
    private readonly Func<Task<string?>>? _clipboardTextProvider;
    private readonly Func<bool> _isEnabled;
    private readonly Func<bool> _isComposerVisible;
    private readonly Func<string> _text;
    private readonly Action<string> _setText;
    private string _dismissedClipboardUrl = string.Empty;

    /// <summary>Initializes a new <see cref="ClipboardLinkSuggestionViewModel"/> over the composer text.</summary>
    public ClipboardLinkSuggestionViewModel(
        Func<Task<string?>>? clipboardTextProvider,
        Func<bool> isEnabled,
        Func<bool> isComposerVisible,
        Func<string> text,
        Action<string> setText)
    {
        ArgumentNullException.ThrowIfNull(isEnabled);
        ArgumentNullException.ThrowIfNull(isComposerVisible);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(setText);

        _clipboardTextProvider = clipboardTextProvider;
        _isEnabled = isEnabled;
        _isComposerVisible = isComposerVisible;
        _text = text;
        _setText = setText;
    }

    /// <summary>First HTTP/HTTPS URL detected on the clipboard when link suggestions are enabled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestedClipboardLink))]
    public partial string SuggestedClipboardLink { get; set; } = string.Empty;

    /// <summary>True when a clipboard link suggestion bar should be displayed above the composer.</summary>
    public bool HasSuggestedClipboardLink => !string.IsNullOrEmpty(this.SuggestedClipboardLink);

    /// <summary>Inspects the clipboard for an HTTP/HTTPS URL when link suggestions are enabled.</summary>
    public async Task RefreshClipboardSuggestionAsync()
    {
        if (!_isEnabled() || !_isComposerVisible() || _clipboardTextProvider is null)
        {
            this.SuggestedClipboardLink = string.Empty;
            return;
        }

        string? clipboardText = await _clipboardTextProvider().ConfigureAwait(true);
        string url = ClipboardUrlExtractor.ExtractFirstHttpUrl(clipboardText);
        if (string.IsNullOrEmpty(url)
            || string.Equals(url, _dismissedClipboardUrl, StringComparison.Ordinal)
            || _text().Contains(url, StringComparison.Ordinal))
        {
            this.SuggestedClipboardLink = string.Empty;
            return;
        }

        this.SuggestedClipboardLink = url;
    }

    /// <summary>Drops the offer once <paramref name="text"/> holds the link.</summary>
    public void OnTextChanged(string text)
    {
        if (!string.IsNullOrEmpty(this.SuggestedClipboardLink)
            && !string.IsNullOrEmpty(text)
            && text.Contains(this.SuggestedClipboardLink, StringComparison.Ordinal))
        {
            this.SuggestedClipboardLink = string.Empty;
        }
    }

    /// <summary>Inserts the suggested clipboard link into the composer.</summary>
    [RelayCommand]
    private void InsertSuggestedClipboardLink()
    {
        if (string.IsNullOrEmpty(this.SuggestedClipboardLink) || !_isComposerVisible())
        {
            return;
        }

        string link = this.SuggestedClipboardLink;
        string current = _text();
        _setText(string.IsNullOrWhiteSpace(current) ? link + " " : current.TrimEnd() + " " + link + " ");
        this.SuggestedClipboardLink = string.Empty;
    }

    /// <summary>Dismisses the current clipboard link suggestion.</summary>
    [RelayCommand]
    private void DismissSuggestedClipboardLink()
    {
        _dismissedClipboardUrl = this.SuggestedClipboardLink;
        this.SuggestedClipboardLink = string.Empty;
    }
}
