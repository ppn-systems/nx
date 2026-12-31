// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Conversations.Labels;

/// <summary>
/// Selectable conversation row in the Add/Edit label room-assignment checklist.
/// </summary>
public sealed partial class LabelRoomOptionViewModel : ObservableObject
{
    private readonly Action? _onChanged;

    /// <summary>Initializes a new <see cref="LabelRoomOptionViewModel"/>.</summary>
    public LabelRoomOptionViewModel(Guid roomId, string title, bool isAssigned, Action? onChanged = null)
    {
        this.RoomId = roomId;
        this.Title = title;
        this.IsAssigned = isAssigned;
        _onChanged = onChanged;
    }

    /// <summary>Room identifier.</summary>
    public Guid RoomId { get; }

    /// <summary>Room display title.</summary>
    public string Title { get; }

    /// <summary>True when this room is assigned to the label being edited.</summary>
    [ObservableProperty]
    public partial bool IsAssigned { get; set; }

    /// <summary>Removes this room from the label being edited.</summary>
    [RelayCommand]
    private void Remove() => this.IsAssigned = false;

    partial void OnIsAssignedChanged(bool value)
    {
        _ = value;
        _onChanged?.Invoke();
    }
}
