// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// ViewModel for the tabbed Sticker / Emoji picker flyout in the message composer.
/// </summary>
public sealed partial class ComposerEmojiPickerViewModel : ObservableObject
{
    private static readonly (string Glyph, string Label, int ColorIndex)[] s_catalog =
    [
        ("👋", "Hi!", 0),
        ("👍", "Good!", 2),
        ("😂", "Haha", 3),
        ("🙏", "Thanks", 1),
        ("👌", "OK", 4),
        ("❤️", "Love", 5),
        ("🎉", "Party", 1),
        ("🚀", "Rocket", 0),
        ("👏", "Clap", 2),
        ("☕", "Coffee", 3),
        ("💼", "Work", 4),
        ("😢", "Sad", 5),
    ];

    private static readonly string[] s_emojis =
    [
        "😀", "😃", "😄", "😁", "😆", "😅", "🤣", "😂",
        "🙂", "😉", "😊", "😇", "🥰", "😍", "🤩", "😘",
        "😋", "😛", "😜", "🤪", "🤔", "🤨", "😐", "😴",
        "🥳", "😎", "🤓", "🥺", "😢", "😭", "😤", "😡",
        "👍", "👎", "👏", "🙌", "🤝", "🙏", "💪", "❤️",
        "🧡", "💛", "💚", "💙", "🔥", "✨", "🎉", "🚀",
    ];

    private readonly LocalizationService _loc;
    private readonly Func<string, Task> _onSendSticker;
    private readonly Action<string> _onInsertEmoji;
    private readonly List<StickerOptionViewModel> _allStickers = [];

    /// <summary>Initializes a new <see cref="ComposerEmojiPickerViewModel"/>.</summary>
    public ComposerEmojiPickerViewModel(
        LocalizationService localization,
        Func<string, Task> onSendSticker,
        Action<string> onInsertEmoji)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(onSendSticker);
        ArgumentNullException.ThrowIfNull(onInsertEmoji);
        _loc = localization;
        _onSendSticker = onSendSticker;
        _onInsertEmoji = onInsertEmoji;

        for (int i = 0; i < s_catalog.Length; i++)
        {
            (string glyph, string label, int colorIndex) = s_catalog[i];
            _allStickers.Add(new StickerOptionViewModel(glyph, label, colorIndex, this.SelectSticker));
        }

        this.FilteredStickers.ReplaceAll(_allStickers);
        this.Emojis = s_emojis;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Filtered sticker options.</summary>
    public ObservableRangeList<StickerOptionViewModel> FilteredStickers { get; } = [];

    /// <summary>Available emoji choices.</summary>
    public IReadOnlyList<string> Emojis { get; }

    /// <summary>True when the Sticker tab is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmojiTab))]
    public partial bool IsStickerTab { get; set; } = true;

    /// <summary>True when the Emoji tab is selected.</summary>
    public bool IsEmojiTab => !this.IsStickerTab;

    /// <summary>Sticker search keyword.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    partial void OnSearchQueryChanged(string value)
    {
        string q = (value ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
        {
            this.FilteredStickers.ReplaceAll(_allStickers);
            return;
        }

        FoldedQuery foldedQuery = FoldedQuery.Create(q);
        List<StickerOptionViewModel> matches = [];
        for (int i = 0; i < _allStickers.Count; i++)
        {
            StickerOptionViewModel s = _allStickers[i];
            if (foldedQuery.Matches(s.Label) || s.Glyph.Contains(q, StringComparison.Ordinal))
            {
                matches.Add(s);
            }
        }

        this.FilteredStickers.ReplaceAll(matches);
    }

    [RelayCommand]
    private void SelectStickerTab() => this.IsStickerTab = true;

    [RelayCommand]
    private void SelectEmojiTab() => this.IsStickerTab = false;

    [RelayCommand]
    private void InsertEmoji(string? emoji)
    {
        if (!string.IsNullOrEmpty(emoji))
        {
            _onInsertEmoji(emoji);
        }
    }

    private void SelectSticker(StickerOptionViewModel sticker)
        => _ = _onSendSticker($"{sticker.Glyph} {sticker.Label}");
}
