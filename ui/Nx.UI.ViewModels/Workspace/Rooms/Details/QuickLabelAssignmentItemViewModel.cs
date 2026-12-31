// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Rooms.Details;

/// <summary>
/// Quick-assign label option shown in the conversation header <c>[Label tag]</c> flyout.
/// </summary>
public sealed partial class QuickLabelAssignmentItemViewModel : ObservableObject
{
    private readonly Func<Guid, Task> _onToggle;

    /// <summary>Initializes a new <see cref="QuickLabelAssignmentItemViewModel"/>.</summary>
    public QuickLabelAssignmentItemViewModel(
        Guid labelId,
        string name,
        int colorIndex,
        bool isAssigned,
        Func<Guid, Task> onToggle)
    {
        this.LabelId = labelId;
        this.Name = name;
        this.ColorIndex = colorIndex;
        this.IsAssigned = isAssigned;
        _onToggle = onToggle;
    }

    /// <summary>Label identifier.</summary>
    public Guid LabelId { get; }

    /// <summary>Label display name.</summary>
    public string Name { get; }

    /// <summary>Label palette index (<c>0..5</c>).</summary>
    public int ColorIndex { get; }

    /// <summary>True when this label is assigned to the active conversation.</summary>
    [ObservableProperty]
    public partial bool IsAssigned { get; set; }

    [RelayCommand]
    private Task ToggleAsync() => _onToggle(this.LabelId);
}
