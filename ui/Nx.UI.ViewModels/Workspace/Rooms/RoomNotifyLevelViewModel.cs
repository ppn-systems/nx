// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Per-room notification level modal of the active internal room.</summary>
public sealed partial class RoomNotifyLevelViewModel : ObservableObject
{
    private readonly IRoomPreferenceWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly IActiveRoomContext _room;
    private readonly Action<ConversationRoomItem> _applyRoom;
    private readonly Action _refreshConversationList;

    // Changes on every open and close, so a late answer never closes or edits a later dialog.
    private int _dialog;

    /// <summary>Initializes a new <see cref="RoomNotifyLevelViewModel"/>.</summary>
    /// <param name="session">Narrow session port used to store the level.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="room">Read-only view of the active room.</param>
    /// <param name="applyRoom">Invoked with the updated room after the server accepted the change.</param>
    /// <param name="refreshConversationList">Re-projects the conversation list after a change.</param>
    public RoomNotifyLevelViewModel(
        IRoomPreferenceWorkspaceSession session,
        LocalizationService localization,
        IActiveRoomContext room,
        Action<ConversationRoomItem> applyRoom,
        Action refreshConversationList)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(applyRoom);
        ArgumentNullException.ThrowIfNull(refreshConversationList);
        _session = session;
        _loc = localization;
        _room = room;
        _applyRoom = applyRoom;
        _refreshConversationList = refreshConversationList;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the notification level modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True after the last choice was not saved.</summary>
    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    /// <summary>Level currently selected in the modal.</summary>
    [ObservableProperty]
    public partial NotifyLevel SelectedLevel { get; set; }

    /// <summary>False for a direct room, where a mentions-only level would not be honoured.</summary>
    public bool IsMentionsOptionVisible => _room.ActiveRoom?.Kind != ConversationKind.Direct;

    /// <summary>Localized effective level of the active room, shown as the subtitle of the notification-level row.</summary>
    public string CurrentLevelText
    {
        get
        {
            ConversationRoomItem? room = _room.ActiveRoom;
            if (room is null)
            {
                return string.Empty;
            }

            return RoomNotifyLevelDefaults.Resolve(room.Kind, room.NotifyLevel) switch
            {
                NotifyLevel.All => _loc.NotifyLevelOptionAll,
                NotifyLevel.Mentions => _loc.NotifyLevelOptionMentions,
                NotifyLevel.None => _loc.NotifyLevelOptionNone,
                NotifyLevel.Default => string.Empty,
                _ => string.Empty,
            };
        }
    }

    /// <summary>Raises change notification for <see cref="CurrentLevelText"/> after the active room changed.</summary>
    public void Refresh() => this.OnPropertyChanged(nameof(this.CurrentLevelText));

    [RelayCommand]
    private void Open()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || _room.IsOmnichannelRoom)
        {
            return;
        }

        this.SaveFailed = false;
        this.SelectedLevel = Selectable(room);
        this.OnPropertyChanged(nameof(this.IsMentionsOptionVisible));
        _dialog++;
        this.IsOpen = true;
    }

    // A DM treats Mentions like All and hides that option, so show All as selected.
    private static NotifyLevel Selectable(ConversationRoomItem room)
        => room.Kind == ConversationKind.Direct && room.NotifyLevel == NotifyLevel.Mentions
            ? NotifyLevel.All
            : room.NotifyLevel;

    [RelayCommand]
    private void Close()
    {
        _dialog++;
        this.IsOpen = false;
    }

    [RelayCommand]
    private void SelectLevel(NotifyLevel level) => this.SelectedLevel = level;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        NotifyLevel level = this.SelectedLevel;
        if (room is null || level == room.NotifyLevel)
        {
            this.IsOpen = false;
            return;
        }

        int dialog = _dialog;
        this.SaveFailed = false;
        OpStatus status = await SaveCall
            .RunAsync(() => _session.SetRoomNotifyLevelAsync(room.RoomId, level), OpStatus.Unavailable)
            .ConfigureAwait(true);

        ConversationRoomItem current = _room.ActiveRoom is { } active && active.RoomId == room.RoomId ? active : room;
        if (status == OpStatus.Ok)
        {
            _applyRoom(current with { NotifyLevel = level });
            _refreshConversationList();
            this.Refresh();
            if (dialog == _dialog)
            {
                this.IsOpen = false;
            }
        }
        else if (_room.ActiveRoom?.RoomId == room.RoomId)
        {
            this.SaveFailed = true;
            if (dialog == _dialog)
            {
                this.SelectedLevel = Selectable(current);
            }
        }
    }
}
