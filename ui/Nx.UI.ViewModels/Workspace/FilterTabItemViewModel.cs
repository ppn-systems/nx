// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Filter pill above the conversation list.
/// </summary>
public sealed partial class FilterTabItemViewModel : ObservableObject
{
    /// <summary>Initializes a new <see cref="FilterTabItemViewModel"/>.</summary>
    public FilterTabItemViewModel(
        ConversationFilterKind kind,
        string label,
        Action<ConversationFilterKind> onSelect)
    {
        this.Kind = kind;
        this.Label = label;
        this.SelectCommand = new RelayCommand(() => onSelect(this.Kind));
    }

    /// <summary>Filter kind.</summary>
    public ConversationFilterKind Kind { get; }

    /// <summary>Localized pill label.</summary>
    [ObservableProperty]
    public partial string Label { get; set; }

    /// <summary>Optional count badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    public partial int BadgeCount { get; set; }

    /// <summary>True when <see cref="BadgeCount"/> is positive.</summary>
    public bool HasBadge => this.BadgeCount > 0;

    /// <summary>True when this filter pill is selected.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Selects this filter pill.</summary>
    public IRelayCommand SelectCommand { get; }
}
