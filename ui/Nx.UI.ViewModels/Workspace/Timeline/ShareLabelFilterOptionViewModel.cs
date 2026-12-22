// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// Label filter toggle inside <see cref="ShareMessageModalViewModel"/>.
/// </summary>
public sealed partial class ShareLabelFilterOptionViewModel : ObservableObject
{
    private readonly Action _onChanged;

    /// <summary>Initializes a new <see cref="ShareLabelFilterOptionViewModel"/>.</summary>
    public ShareLabelFilterOptionViewModel(
        Guid labelId,
        string name,
        byte colorIndex,
        IReadOnlyList<Guid> roomIds,
        Action onChanged)
    {
        this.LabelId = labelId;
        this.Name = name;
        this.ColorIndex = colorIndex;
        this.RoomIds = roomIds;
        _onChanged = onChanged;
    }

    /// <summary>Label identifier.</summary>
    public Guid LabelId { get; }

    /// <summary>Label display name.</summary>
    public string Name { get; }

    /// <summary>Label palette index (<c>0..7</c>).</summary>
    public byte ColorIndex { get; }

    /// <summary>Rooms tagged with this label.</summary>
    public IReadOnlyList<Guid> RoomIds { get; }

    /// <summary>True when filtering share targets by this label.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        _ = value;
        _onChanged();
    }

    [RelayCommand]
    private void Toggle() => this.IsSelected = !this.IsSelected;
}
