// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Group-management switches of the details drawer; each toggle saves the room fire-and-forget.</summary>
public sealed partial class RoomManagementViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly IActiveRoomContext _room;
    private readonly Func<bool> _canManage;
    private readonly Action<ConversationRoomItem> _applyRoom;
    private bool _suppressSave;

    /// <summary>Creates the switches over the active-room context.</summary>
    public RoomManagementViewModel(
        IWorkspaceSession session,
        IActiveRoomContext room,
        Func<bool> canManage,
        Action<ConversationRoomItem> applyRoom)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(canManage);
        ArgumentNullException.ThrowIfNull(applyRoom);
        _session = session;
        _room = room;
        _canManage = canManage;
        _applyRoom = applyRoom;
    }

    /// <summary>Manage-group switch: allow non-admin members to edit group name/avatar.</summary>
    [ObservableProperty]
    public partial bool AllowChangeGroupInfo { get; set; }

    /// <summary>Manage-group switch: allow non-admin members to pin messages.</summary>
    [ObservableProperty]
    public partial bool AllowPinMessages { get; set; }

    /// <summary>Manage-group switch: allow non-admin members to create board notes.</summary>
    [ObservableProperty]
    public partial bool AllowCreateNotes { get; set; }

    /// <summary>Manage-group switch: allow non-admin members to send messages.</summary>
    [ObservableProperty]
    public partial bool AllowSendMessages { get; set; } = true;

    /// <summary>Manage-group switch: highlight Owner/Admin messages with a key badge.</summary>
    [ObservableProperty]
    public partial bool HighlightAdminMessages { get; set; } = true;

    /// <summary>Manage-group switch: allow newly added members to read prior messages.</summary>
    [ObservableProperty]
    public partial bool AllowNewMemberHistory { get; set; } = true;

    /// <summary>Loads the six switches from <paramref name="room"/> without saving.</summary>
    public void Load(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        _suppressSave = true;
        try
        {
            this.AllowChangeGroupInfo = (room.MemberPermissions & RoomMemberPermissions.ChangeNameAndAvatar) != 0;
            this.AllowPinMessages = (room.MemberPermissions & RoomMemberPermissions.PinMessagesAndNotes) != 0;
            this.AllowCreateNotes = (room.MemberPermissions & RoomMemberPermissions.CreateNotesAndReminders) != 0;
            this.AllowSendMessages = (room.MemberPermissions & RoomMemberPermissions.SendMessages) != 0;
            this.HighlightAdminMessages = room.HighlightAdminMessages;
            this.AllowNewMemberHistory = room.AllowNewMemberHistory;
        }
        finally
        {
            _suppressSave = false;
        }
    }

    partial void OnAllowChangeGroupInfoChanged(bool value) => this.TriggerSave();
    partial void OnAllowPinMessagesChanged(bool value) => this.TriggerSave();
    partial void OnAllowCreateNotesChanged(bool value) => this.TriggerSave();
    partial void OnAllowSendMessagesChanged(bool value) => this.TriggerSave();
    partial void OnHighlightAdminMessagesChanged(bool value) => this.TriggerSave();
    partial void OnAllowNewMemberHistoryChanged(bool value) => this.TriggerSave();

    private void TriggerSave()
    {
        if (!_suppressSave)
        {
            _ = this.SaveAsync();
        }
    }

    private async Task SaveAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || !_canManage())
        {
            return;
        }

        RoomMemberPermissions perms = RoomMemberPermissions.None;
        if (this.AllowChangeGroupInfo)
        {
            perms |= RoomMemberPermissions.ChangeNameAndAvatar;
        }

        if (this.AllowPinMessages)
        {
            perms |= RoomMemberPermissions.PinMessagesAndNotes;
        }

        if (this.AllowCreateNotes)
        {
            perms |= RoomMemberPermissions.CreateNotesAndReminders;
        }

        if (this.AllowSendMessages)
        {
            perms |= RoomMemberPermissions.SendMessages;
        }

        OpStatus status = await _session.UpdateRoomManagementAsync(
            room.RoomId,
            perms,
            this.HighlightAdminMessages,
            this.AllowNewMemberHistory,
            room.DisappearingSeconds).ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            ConversationRoomItem updated = room with
            {
                MemberPermissions = perms,
                HighlightAdminMessages = this.HighlightAdminMessages,
                AllowNewMemberHistory = this.AllowNewMemberHistory,
            };
            _applyRoom(updated);
        }
    }
}
