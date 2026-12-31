// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Conversations.Labels;

/// <summary>
/// Selectable color swatch option (<c>0..7</c>) in the Add/Edit conversation label picker.
/// </summary>
public sealed partial class LabelColorSwatchViewModel : ObservableObject
{
    private readonly Action<byte> _onSelected;

    /// <summary>Initializes a new <see cref="LabelColorSwatchViewModel"/>.</summary>
    public LabelColorSwatchViewModel(byte colorIndex, Action<byte> onSelected)
    {
        ArgumentNullException.ThrowIfNull(onSelected);
        this.ColorIndex = colorIndex;
        _onSelected = onSelected;
    }

    /// <summary>Palette color index (<c>0..7</c>).</summary>
    public byte ColorIndex { get; }

    /// <summary>True when this color is currently selected.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Selects this palette color.</summary>
    [RelayCommand]
    private void Select() => _onSelected(this.ColorIndex);
}
