// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Conversations;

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
    [NotifyPropertyChangedFor(nameof(Name))]
    public partial string Label { get; set; }

    /// <summary>How many conversations the tab holds; empty when there is nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCount))]
    [NotifyPropertyChangedFor(nameof(Name))]
    public partial string CountText { get; set; } = string.Empty;

    /// <summary>True when <see cref="CountText"/> is shown.</summary>
    public bool HasCount => this.CountText.Length > 0;

    /// <summary>The tab's name for assistive technology.</summary>
    public string Name => this.HasCount ? string.Concat(this.Label, " ", this.CountText) : this.Label;

    /// <summary>True when this filter pill is selected.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Selects this filter pill.</summary>
    public IRelayCommand SelectCommand { get; }
}
