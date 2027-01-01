// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Conversations.Labels;

/// <summary>
/// Conversation label row shared by the sidebar <c>Labels</c> filter flyout and the Manage Labels dialog.
/// </summary>
public sealed partial class ConversationLabelOptionViewModel : ObservableObject
{
    private readonly Action _onFilterChanged;
    private readonly Action<Guid> _onEditRequested;
    private readonly Func<Guid, System.Threading.Tasks.Task> _onDeleteRequested;

    /// <summary>Initializes a new <see cref="ConversationLabelOptionViewModel"/>.</summary>
    public ConversationLabelOptionViewModel(
        Guid labelId,
        string name,
        int colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        bool isFilterChecked,
        Action onFilterChanged,
        Action<Guid> onEditRequested,
        Func<Guid, System.Threading.Tasks.Task> onDeleteRequested)
    {
        ArgumentNullException.ThrowIfNull(onFilterChanged);
        ArgumentNullException.ThrowIfNull(onEditRequested);
        ArgumentNullException.ThrowIfNull(onDeleteRequested);

        this.LabelId = labelId;
        this.Name = name;
        this.ColorIndex = colorIndex;
        this.SortOrder = sortOrder;
        this.RoomIds = roomIds;
        this.IsFilterChecked = isFilterChecked;
        _onFilterChanged = onFilterChanged;
        _onEditRequested = onEditRequested;
        _onDeleteRequested = onDeleteRequested;
    }

    /// <summary>Label identifier.</summary>
    public Guid LabelId { get; }

    /// <summary>Display sort order.</summary>
    public int SortOrder { get; }

    /// <summary>Room identifiers assigned to this label.</summary>
    public IReadOnlyList<Guid> RoomIds { get; }

    /// <summary>Label display name.</summary>
    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>Palette color index (<c>0..7</c>).</summary>
    [ObservableProperty]
    public partial int ColorIndex { get; set; }

    /// <summary>True when this label is checked in the sidebar <c>Labels</c> filter flyout.</summary>
    [ObservableProperty]
    public partial bool IsFilterChecked { get; set; }

    /// <summary>Opens the edit view for this label.</summary>
    [RelayCommand]
    private void Edit() => _onEditRequested(this.LabelId);

    /// <summary>Deletes this label.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private System.Threading.Tasks.Task DeleteAsync() => _onDeleteRequested(this.LabelId);

    partial void OnIsFilterCheckedChanged(bool value)
    {
        _ = value;
        _onFilterChanged();
    }
}
