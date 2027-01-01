// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// A dialog that changes something of the room it was opened for. It can be closed, or the member can go to another room,
/// while the server's answer is on the way, so an answer acts only on the opening that asked.
/// </summary>
public abstract partial class RoomDialogViewModel : ObservableObject
{
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private Guid _roomId;

    // Changes on every open and close, so a late answer never closes or edits a later dialog.
    private int _opening;

    private protected RoomDialogViewModel(LocalizationService localization, IActiveRoomContext room, Func<Guid, ConversationRoomItem?> findRoom)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(findRoom);
        this.L = localization;
        this.Room = room;
        _findRoom = findRoom;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>True when the dialog is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True after the last change was not saved.</summary>
    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    private protected IActiveRoomContext Room { get; }

    // The room of this opening.
    private protected Guid RoomId => _roomId;

    private protected int Opening => _opening;

    private protected ConversationRoomItem? FindRoom(Guid roomId) => _findRoom(roomId);

    private protected bool IsOnScreen(Guid roomId) => this.Room.ActiveRoom?.RoomId == roomId;

    private protected void Show(Guid roomId)
    {
        _roomId = roomId;
        _opening++;
        this.IsOpen = true;
    }

    // Nothing is sent for a room that is no longer listed.
    private protected ConversationRoomItem? RoomToSave()
    {
        ConversationRoomItem? room = _findRoom(_roomId);
        if (room is null)
        {
            this.SaveFailed = true;
        }

        return room;
    }

    private protected Task<T> SaveAsync<T>(Func<Task<T>> call, T onFailure)
    {
        this.SaveFailed = false;
        return SessionCallGuard.RunAsync(call, onFailure);
    }

    [RelayCommand]
    private void Close()
    {
        _opening++;
        this.IsOpen = false;

        // A failure of another room's dialog must not stay behind on the room that is shown.
        if (!this.IsOnScreen(_roomId))
        {
            this.SaveFailed = false;
        }
    }
}
