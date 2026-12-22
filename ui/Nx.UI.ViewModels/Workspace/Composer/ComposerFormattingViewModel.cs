// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>The rich text formatting bar of the composer and what each of its buttons does to the text.</summary>
public sealed partial class ComposerFormattingViewModel : ObservableObject
{
    private readonly Func<string> _text;
    private readonly Action<string> _setText;
    private readonly Action _closeToolGrid;

    /// <summary>Initializes a new <see cref="ComposerFormattingViewModel"/> over the composer text.</summary>
    public ComposerFormattingViewModel(Func<string> text, Action<string> setText, Action closeToolGrid)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(setText);
        ArgumentNullException.ThrowIfNull(closeToolGrid);

        _text = text;
        _setText = setText;
        _closeToolGrid = closeToolGrid;
    }

    /// <summary>Raised when a formatting button requests wrapping or prefixing the current selection.</summary>
    public event Action<string, string, bool>? ApplyTextFormatRequested;

    /// <summary>True when the rich text formatting bar below the composer is visible.</summary>
    [ObservableProperty]
    public partial bool IsFormattingToolbarOpen { get; set; }

    [RelayCommand]
    private void ToggleFormattingToolbar()
    {
        _closeToolGrid();
        this.IsFormattingToolbarOpen = !this.IsFormattingToolbarOpen;
    }

    [RelayCommand]
    private void FormatBold() => this.ApplyFormatOrFallback("**", "**", isLinePrefix: false);

    [RelayCommand]
    private void FormatItalic() => this.ApplyFormatOrFallback("*", "*", isLinePrefix: false);

    [RelayCommand]
    private void FormatUnderline() => this.ApplyFormatOrFallback("__", "__", isLinePrefix: false);

    [RelayCommand]
    private void FormatStrikethrough() => this.ApplyFormatOrFallback("~~", "~~", isLinePrefix: false);

    [RelayCommand]
    private void FormatCode() => this.ApplyFormatOrFallback("`", "`", isLinePrefix: false);

    [RelayCommand]
    private void FormatHeading() => this.ApplyFormatOrFallback("# ", string.Empty, isLinePrefix: true);

    [RelayCommand]
    private void FormatBulletList() => this.ApplyFormatOrFallback("- ", string.Empty, isLinePrefix: true);

    [RelayCommand]
    private void FormatNumberedList() => this.ApplyFormatOrFallback("1. ", string.Empty, isLinePrefix: true);

    [RelayCommand]
    private void ClearFormatting()
    {
        string current = _text();
        if (string.IsNullOrEmpty(current))
        {
            return;
        }

        _setText(current
            .Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("~~", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal));
    }

    // The view wraps the selection; without one listening the whole text is wrapped.
    private void ApplyFormatOrFallback(string prefix, string suffix, bool isLinePrefix)
    {
        if (this.ApplyTextFormatRequested is not null)
        {
            this.ApplyTextFormatRequested.Invoke(prefix, suffix, isLinePrefix);
            return;
        }

        string current = _text() ?? string.Empty;
        _setText(isLinePrefix ? prefix + current : prefix + current + suffix);
    }
}
