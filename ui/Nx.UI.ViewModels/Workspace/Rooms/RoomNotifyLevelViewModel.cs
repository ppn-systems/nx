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

/// <summary>Per-room notification level modal of the internal room it was opened for.</summary>
public sealed partial class RoomNotifyLevelViewModel : RoomDialogViewModel
{
    private readonly IRoomPreferenceWorkspaceSession _session;
    private ConversationKind _openedKind;
    private readonly Action<ConversationRoomItem> _applyRoom;
    private readonly Action _refreshConversationList;

    /// <summary>Initializes a new <see cref="RoomNotifyLevelViewModel"/>.</summary>
    /// <param name="session">Narrow session port used to store the level.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="room">Read-only view of the active room.</param>
    /// <param name="findRoom">The room as the host holds it now; null when it is not listed.</param>
    /// <param name="applyRoom">Invoked with the updated room after the server accepted the change.</param>
    /// <param name="refreshConversationList">Re-projects the conversation list after a change.</param>
    public RoomNotifyLevelViewModel(
        IRoomPreferenceWorkspaceSession session,
        LocalizationService localization,
        IActiveRoomContext room,
        Func<Guid, ConversationRoomItem?> findRoom,
        Action<ConversationRoomItem> applyRoom,
        Action refreshConversationList)
        : base(localization, room, findRoom)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(applyRoom);
        ArgumentNullException.ThrowIfNull(refreshConversationList);
        _session = session;
        _applyRoom = applyRoom;
        _refreshConversationList = refreshConversationList;
    }

    /// <summary>Level currently selected in the modal.</summary>
    [ObservableProperty]
    public partial NotifyLevel SelectedLevel { get; set; }

    /// <summary>False for a direct room, where a mentions-only level would not be honoured.</summary>
    public bool IsMentionsOptionVisible
        => (this.IsOpen ? _openedKind : this.Room.ActiveRoom?.Kind) != ConversationKind.Direct;

    /// <summary>Localized effective level of the active room, shown as the subtitle of the notification-level row.</summary>
    public string CurrentLevelText
    {
        get
        {
            ConversationRoomItem? room = this.Room.ActiveRoom;
            if (room is null)
            {
                return string.Empty;
            }

            return RoomNotifyLevelDefaults.Resolve(room.Kind, room.NotifyLevel) switch
            {
                NotifyLevel.All => this.L.NotifyLevelOptionAll,
                NotifyLevel.Mentions => this.L.NotifyLevelOptionMentions,
                NotifyLevel.None => this.L.NotifyLevelOptionNone,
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
        ConversationRoomItem? room = this.Room.ActiveRoom;
        if (room is null || this.Room.IsOmnichannelRoom)
        {
            return;
        }

        this.SaveFailed = false;
        this.SelectedLevel = Selectable(room);
        _openedKind = room.Kind;
        this.Show(room.RoomId);
        this.OnPropertyChanged(nameof(this.IsMentionsOptionVisible));
    }

    // A DM treats Mentions like All and hides that option, so show All as selected.
    private static NotifyLevel Selectable(ConversationRoomItem room)
        => room.Kind == ConversationKind.Direct && room.NotifyLevel == NotifyLevel.Mentions
            ? NotifyLevel.All
            : room.NotifyLevel;

    [RelayCommand]
    private void SelectLevel(NotifyLevel level) => this.SelectedLevel = level;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync()
    {
        Guid roomId = this.RoomId;
        ConversationRoomItem? room = this.RoomToSave();
        NotifyLevel level = this.SelectedLevel;
        if (room is null)
        {
            return;
        }

        if (level == room.NotifyLevel)
        {
            this.IsOpen = false;
            return;
        }

        int opening = this.Opening;
        OpStatus status = await this
            .SaveAsync(() => _session.SetRoomNotifyLevelAsync(roomId, level), OpStatus.Unavailable)
            .ConfigureAwait(true);

        ConversationRoomItem? current = this.FindRoom(roomId);
        if (status == OpStatus.Ok)
        {
            if (current is not null)
            {
                _applyRoom(current with { NotifyLevel = level });
            }

            _refreshConversationList();
            this.Refresh();
            if (opening == this.Opening)
            {
                this.IsOpen = false;
            }
        }
        else if (opening == this.Opening || this.IsOnScreen(roomId))
        {
            this.SaveFailed = true;
            if (opening == this.Opening)
            {
                this.SelectedLevel = Selectable(current ?? room);
            }
        }
    }
}
