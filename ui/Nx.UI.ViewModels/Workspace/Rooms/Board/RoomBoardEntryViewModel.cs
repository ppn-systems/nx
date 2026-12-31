// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Rooms.Board;

/// <summary>
/// Presentation item for a note or reminder on the Group / 1-1 Board sub-pane.
/// </summary>
public sealed partial class RoomBoardEntryViewModel
{
    private readonly Func<Guid, Task> _onDelete;
    private readonly Action _onEdit;

    /// <summary>Initializes a new <see cref="RoomBoardEntryViewModel"/>.</summary>
    public RoomBoardEntryViewModel(
        Guid itemId,
        string title,
        string content,
        string authorDisplayName,
        string timestampText,
        Func<Guid, Task> onDelete,
        Action onEdit,
        string dueText,
        bool isDuePassed)
    {
        this.ItemId = itemId;
        this.Title = title;
        this.Content = content;
        this.AuthorDisplayName = authorDisplayName;
        this.TimestampText = timestampText;
        _onDelete = onDelete;
        _onEdit = onEdit;
        this.DueText = dueText;
        this.IsDuePassed = isDuePassed;
    }

    /// <summary>Board item identifier.</summary>
    public Guid ItemId { get; }

    /// <summary>Item title.</summary>
    public string Title { get; }

    /// <summary>Item body content.</summary>
    public string Content { get; }

    /// <summary>Creator display name.</summary>
    public string AuthorDisplayName { get; }

    /// <summary>Formatted creation/update timestamp.</summary>
    public string TimestampText { get; }

    /// <summary>The reminder's date and time; empty for a note.</summary>
    public string DueText { get; }

    /// <summary>True for a reminder.</summary>
    public bool IsReminder => this.DueText.Length > 0;

    /// <summary>True for a reminder whose time has passed.</summary>
    public bool IsDuePassed { get; }

    [RelayCommand]
    private void Edit() => _onEdit();

    [RelayCommand]
    private Task DeleteAsync() => _onDelete(this.ItemId);
}
