// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Timeline.Forwarding;

/// <summary>
/// Selectable conversation destination row inside <see cref="ShareMessageDialogViewModel"/>.
/// </summary>
public sealed partial class ShareTargetItemViewModel : ObservableObject
{
    private readonly Action _onSelectionChanged;

    /// <summary>Initializes a new <see cref="ShareTargetItemViewModel"/>.</summary>
    public ShareTargetItemViewModel(
        Guid roomId,
        ConversationKind kind,
        string title,
        string initials,
        int colorIndex,
        Action onSelectionChanged)
    {
        this.RoomId = roomId;
        this.Kind = kind;
        this.Title = title;
        this.Initials = initials;
        this.ColorIndex = colorIndex;
        _onSelectionChanged = onSelectionChanged;
    }

    /// <summary>Destination room identifier.</summary>
    public Guid RoomId { get; }

    /// <summary>Conversation kind.</summary>
    public ConversationKind Kind { get; }

    /// <summary>Display title.</summary>
    public string Title { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index (<c>0..5</c>).</summary>
    public int ColorIndex { get; }

    /// <summary>True when this conversation is checked for forwarding.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        _ = value;
        _onSelectionChanged();
    }

    [RelayCommand]
    private void ToggleSelect() => this.IsSelected = !this.IsSelected;
}
