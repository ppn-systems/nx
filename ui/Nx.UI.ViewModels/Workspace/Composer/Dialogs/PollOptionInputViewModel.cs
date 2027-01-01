// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Composer.Dialogs;

/// <summary>
/// Editable option row inside <see cref="CreatePollDialogViewModel"/>.
/// </summary>
public sealed partial class PollOptionInputViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private readonly Action<PollOptionInputViewModel> _onRemove;

    /// <summary>Initializes a new <see cref="PollOptionInputViewModel"/>.</summary>
    public PollOptionInputViewModel(
        string placeholder,
        bool canRemove,
        Action onChanged,
        Action<PollOptionInputViewModel> onRemove)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        ArgumentNullException.ThrowIfNull(onRemove);
        this.Placeholder = placeholder;
        this.CanRemove = canRemove;
        _onChanged = onChanged;
        _onRemove = onRemove;
    }

    /// <summary>Localized option placeholder.</summary>
    public string Placeholder { get; }

    /// <summary>True when more than 2 options exist and this option may be removed.</summary>
    [ObservableProperty]
    public partial bool CanRemove { get; set; }

    /// <summary>Option text entered by the user.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    partial void OnTextChanged(string value)
    {
        _ = value;
        _onChanged();
    }

    [RelayCommand]
    private void Remove() => _onRemove(this);
}
