// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Composer.Panels;

/// <summary>
/// Built-in sticker card option inside the composer sticker/emoji picker.
/// </summary>
public sealed class StickerOptionViewModel
{
    /// <summary>Initializes a new <see cref="StickerOptionViewModel"/>.</summary>
    public StickerOptionViewModel(
        string glyph,
        string label,
        Action<StickerOptionViewModel> onSelect)
    {
        ArgumentNullException.ThrowIfNull(onSelect);
        this.Glyph = glyph;
        this.Label = label;
        this.SelectCommand = new RelayCommand(() => onSelect(this));
    }

    /// <summary>Large sticker glyph.</summary>
    public string Glyph { get; }

    /// <summary>Short sticker caption.</summary>
    public string Label { get; }

    /// <summary>Sends this sticker into the active conversation.</summary>
    public IRelayCommand SelectCommand { get; }
}
