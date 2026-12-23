// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Group-management switches of the details drawer; each toggle saves the room. One save per room runs at a time.</summary>
public sealed partial class RoomManagementViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly Func<bool> _canManage;
    private readonly Action<ConversationRoomItem> _applyRoom;
    private readonly Dictionary<Guid, Switches> _pending = [];
    private Guid _shownRoomId;
    private bool _suppressSave;

    /// <summary>Creates the switches over the active-room context.</summary>
    public RoomManagementViewModel(
        IWorkspaceSession session,
        IActiveRoomContext room,
        Func<Guid, ConversationRoomItem?> findRoom,
        Func<bool> canManage,
        Action<ConversationRoomItem> applyRoom,
        LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(canManage);
        ArgumentNullException.ThrowIfNull(applyRoom);
        ArgumentNullException.ThrowIfNull(localization);
        this.L = localization;
        _session = session;
        _room = room;
        _findRoom = findRoom;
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

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>True after a switch of the shown room was not saved.</summary>
    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    /// <summary>Loads the six switches from <paramref name="room"/> without saving; a save in flight keeps its values.</summary>
    public void Load(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (_shownRoomId != room.RoomId)
        {
            _shownRoomId = room.RoomId;
            this.SaveFailed = false;
        }

        this.Show(_pending.TryGetValue(room.RoomId, out Switches wanted) ? wanted : Switches.Of(room));
    }

    private void Show(Switches switches)
    {
        _suppressSave = true;
        try
        {
            this.AllowChangeGroupInfo = (switches.Permissions & RoomMemberPermissions.ChangeNameAndAvatar) != 0;
            this.AllowPinMessages = (switches.Permissions & RoomMemberPermissions.PinMessagesAndNotes) != 0;
            this.AllowCreateNotes = (switches.Permissions & RoomMemberPermissions.CreateNotesAndReminders) != 0;
            this.AllowSendMessages = (switches.Permissions & RoomMemberPermissions.SendMessages) != 0;
            this.HighlightAdminMessages = switches.HighlightAdminMessages;
            this.AllowNewMemberHistory = switches.AllowNewMemberHistory;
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
        if (_suppressSave || _room.ActiveRoom is not { } room || !_canManage())
        {
            return;
        }

        this.SaveFailed = false;
        bool saving = _pending.ContainsKey(room.RoomId);
        _pending[room.RoomId] = this.Current();
        if (!saving)
        {
            _ = this.SaveAsync(room);
        }
    }

    private Switches Current()
    {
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

        return new Switches(perms, this.HighlightAdminMessages, this.AllowNewMemberHistory);
    }

    // Sends the newest wanted values until they are the saved ones, so an earlier answer never undoes a later change.
    private async Task SaveAsync(ConversationRoomItem room)
    {
        Guid roomId = room.RoomId;
        Switches saved = Switches.Of(room);
        ConversationRoomItem latest = room;
        bool failed = false;
        try
        {
            while (_pending[roomId] is var wanted && wanted != saved)
            {
                int disappearingSeconds = this.HeldOr(latest).DisappearingSeconds;
                OpStatus status = await SaveCall.RunAsync(
                    () => _session.UpdateRoomManagementAsync(
                        roomId,
                        wanted.Permissions,
                        wanted.HighlightAdminMessages,
                        wanted.AllowNewMemberHistory,
                        disappearingSeconds),
                    OpStatus.Unavailable).ConfigureAwait(true);

                if (status == OpStatus.Ok)
                {
                    saved = wanted;
                    latest = this.HeldOr(latest) with
                    {
                        MemberPermissions = wanted.Permissions,
                        HighlightAdminMessages = wanted.HighlightAdminMessages,
                        AllowNewMemberHistory = wanted.AllowNewMemberHistory,
                    };
                    _applyRoom(latest);
                }
                else
                {
                    // A call that failed at once must not put the switch back while the binding is still writing it.
                    await Task.Yield();
                    if (_pending[roomId] == wanted)
                    {
                        failed = true;
                        break;
                    }
                }
            }
        }
        finally
        {
            _ = _pending.Remove(roomId);
            if (_room.ActiveRoom?.RoomId == roomId)
            {
                this.Show(saved);
                this.SaveFailed = failed;
            }
        }
    }

    private ConversationRoomItem HeldOr(ConversationRoomItem fallback) => _findRoom(fallback.RoomId) ?? fallback;

    private readonly record struct Switches(
        RoomMemberPermissions Permissions,
        bool HighlightAdminMessages,
        bool AllowNewMemberHistory)
    {
        internal static Switches Of(ConversationRoomItem room)
            => new(
                room.MemberPermissions & (RoomMemberPermissions.ChangeNameAndAvatar
                    | RoomMemberPermissions.PinMessagesAndNotes
                    | RoomMemberPermissions.CreateNotesAndReminders
                    | RoomMemberPermissions.SendMessages),
                room.HighlightAdminMessages,
                room.AllowNewMemberHistory);
    }
}
