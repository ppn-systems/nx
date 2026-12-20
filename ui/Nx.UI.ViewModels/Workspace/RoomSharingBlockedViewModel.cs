// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>"Block sharing" privacy toggle of the active internal room (deterrence only, honest-client enforcement).</summary>
public sealed partial class RoomSharingBlockedViewModel : ObservableObject
{
    private readonly IRoomManagementWorkspaceSession _session;
    private readonly IActiveRoomContext _room;
    private readonly Func<bool> _canManage;
    private readonly Action<ConversationRoomItem> _applyRoom;

    /// <summary>Initializes a new <see cref="RoomSharingBlockedViewModel"/>.</summary>
    /// <param name="session">Narrow session port used to store the flag.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="room">Read-only view of the active room.</param>
    /// <param name="canManage">Whether the caller may change room settings.</param>
    /// <param name="applyRoom">Invoked with the updated room after the server accepted the change.</param>
    public RoomSharingBlockedViewModel(
        IRoomManagementWorkspaceSession session,
        LocalizationService localization,
        IActiveRoomContext room,
        Func<bool> canManage,
        Action<ConversationRoomItem> applyRoom)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(canManage);
        ArgumentNullException.ThrowIfNull(applyRoom);
        _session = session;
        this.L = localization;
        _room = room;
        _canManage = canManage;
        _applyRoom = applyRoom;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>True when the active room has the flag on.</summary>
    [ObservableProperty]
    public partial bool IsBlocked { get; set; }

    /// <summary>False for omnichannel rooms, where the row is hidden.</summary>
    public bool IsApplicable => !_room.IsOmnichannelRoom;

    /// <summary>
    /// True when the caller may flip the flag. Mirrors the server's <c>RoomAuthorizer.CanManageRoomSettings</c>:
    /// any member of a direct room, otherwise the caller must manage the room.
    /// </summary>
    public bool CanToggle => this.IsApplicable && this.MayManageActiveRoom();

    /// <summary>Raises change notification for <see cref="IsApplicable"/> and <see cref="CanToggle"/> after the active room or the caller's role changed.</summary>
    public void Refresh()
    {
        this.OnPropertyChanged(nameof(this.IsApplicable));
        this.OnPropertyChanged(nameof(this.CanToggle));
    }

    private bool MayManageActiveRoom()
        => _room.ActiveRoom is { } room && (room.Kind == ConversationKind.Direct || _canManage());

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ToggleAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || !this.CanToggle)
        {
            return;
        }

        bool next = !room.IsSharingBlocked;
        OpStatus status = await _session.SetRoomSharingBlockedAsync(room.RoomId, next).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            _applyRoom(room with { IsSharingBlocked = next });
            this.IsBlocked = next;
        }
    }
}
