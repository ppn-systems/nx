// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>"Block sharing" privacy toggle of the active internal room (deterrence only, honest-client enforcement).</summary>
public sealed partial class RoomSharingBlockedViewModel : ObservableObject
{
    private readonly IRoomManagementWorkspaceSession _session;
    private readonly IActiveRoomContext _room;
    private readonly Func<bool> _canManage;
    private readonly Func<bool> _callerIsOrganizationAdmin;
    private readonly Action<ConversationRoomItem> _applyRoom;

    /// <summary>Initializes a new <see cref="RoomSharingBlockedViewModel"/>.</summary>
    /// <param name="session">Narrow session port used to store the flag.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="room">Read-only view of the active room.</param>
    /// <param name="canManage">Whether the caller is a room Owner/Moderator of the active room.</param>
    /// <param name="callerIsOrganizationAdmin">Server-computed organization Admin/Owner flag of the caller.</param>
    /// <param name="applyRoom">Invoked with the updated room after the server accepted the change.</param>
    public RoomSharingBlockedViewModel(
        IRoomManagementWorkspaceSession session,
        LocalizationService localization,
        IActiveRoomContext room,
        Func<bool> canManage,
        Func<bool> callerIsOrganizationAdmin,
        Action<ConversationRoomItem> applyRoom)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(canManage);
        ArgumentNullException.ThrowIfNull(callerIsOrganizationAdmin);
        ArgumentNullException.ThrowIfNull(applyRoom);
        _session = session;
        this.L = localization;
        _room = room;
        _canManage = canManage;
        _callerIsOrganizationAdmin = callerIsOrganizationAdmin;
        _applyRoom = applyRoom;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>True when the active room has the flag on.</summary>
    [ObservableProperty]
    public partial bool IsBlocked { get; set; }

    /// <summary>True after the last change was not saved.</summary>
    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    /// <summary>False for omnichannel rooms, where the row is hidden.</summary>
    public bool IsApplicable => !_room.IsOmnichannelRoom;

    /// <summary>
    /// True when the caller may flip the flag. Evaluates <see cref="RoomSettingsAccess"/>, the same rule as the
    /// server's <c>RoomAuthorizer.CanManageRoomSettings</c>.
    /// </summary>
    public bool CanToggle => this.IsApplicable && this.MayManageActiveRoom();

    /// <summary>Raises change notification for <see cref="IsApplicable"/> and <see cref="CanToggle"/> after the active room or the caller's role changed.</summary>
    public void Refresh()
    {
        this.OnPropertyChanged(nameof(this.IsApplicable));
        this.OnPropertyChanged(nameof(this.CanToggle));
    }

    private bool MayManageActiveRoom()
    {
        if (_room.ActiveRoom is not { } room || room.IsClosed)
        {
            return false;
        }

        // The active room is one the caller lists, so they are a member; canManage is the room Owner/Moderator flag.
        bool isDirectRoom = room.Kind == ConversationKind.Direct;
        return RoomSettingsAccess.CanManage(isDirectRoom, true, _canManage(), _callerIsOrganizationAdmin());
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ToggleAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || !this.CanToggle)
        {
            return;
        }

        bool next = !room.IsSharingBlocked;
        this.SaveFailed = false;

        // The switch already shows the new value; holding it here lets a failure put it back.
        this.IsBlocked = next;
        OpStatus status = await SaveCall
            .RunAsync(() => _session.SetRoomSharingBlockedAsync(room.RoomId, next), OpStatus.Unavailable)
            .ConfigureAwait(true);

        ConversationRoomItem current = _room.ActiveRoom is { } active && active.RoomId == room.RoomId ? active : room;
        bool isShown = _room.ActiveRoom?.RoomId == room.RoomId;
        if (status == OpStatus.Ok)
        {
            _applyRoom(current with { IsSharingBlocked = next });
        }

        if (isShown)
        {
            this.IsBlocked = status == OpStatus.Ok ? next : current.IsSharingBlocked;
            this.SaveFailed = status != OpStatus.Ok;
        }
    }
}
