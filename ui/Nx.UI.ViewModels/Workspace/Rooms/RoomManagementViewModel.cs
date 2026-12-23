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
    // Per room with a save running: only the switches the user changed that are not saved yet.
    private readonly Dictionary<Guid, Changes> _pending = [];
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

        this.Show(_pending.TryGetValue(room.RoomId, out Changes unsaved) ? unsaved.ApplyTo(room) : room);
    }

    private void Show(ConversationRoomItem room)
    {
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

    partial void OnAllowChangeGroupInfoChanged(bool value) => this.TriggerSave(Changes.Of(RoomMemberPermissions.ChangeNameAndAvatar, value));
    partial void OnAllowPinMessagesChanged(bool value) => this.TriggerSave(Changes.Of(RoomMemberPermissions.PinMessagesAndNotes, value));
    partial void OnAllowCreateNotesChanged(bool value) => this.TriggerSave(Changes.Of(RoomMemberPermissions.CreateNotesAndReminders, value));
    partial void OnAllowSendMessagesChanged(bool value) => this.TriggerSave(Changes.Of(RoomMemberPermissions.SendMessages, value));
    partial void OnHighlightAdminMessagesChanged(bool value) => this.TriggerSave(new Changes { HighlightAdminMessages = value });
    partial void OnAllowNewMemberHistoryChanged(bool value) => this.TriggerSave(new Changes { AllowNewMemberHistory = value });

    private void TriggerSave(Changes change)
    {
        if (_suppressSave || _room.ActiveRoom is not { } room || !_canManage())
        {
            return;
        }

        this.SaveFailed = false;
        bool saving = _pending.TryGetValue(room.RoomId, out Changes unsaved);
        _pending[room.RoomId] = unsaved.With(change);
        if (!saving)
        {
            _ = this.SaveAsync(room);
        }
    }

    // Sends the held room with the unsaved changes until nothing differs, so that an earlier answer never undoes a later
    // change and a switch the user did not touch keeps what somebody else set.
    private async Task SaveAsync(ConversationRoomItem room)
    {
        Guid roomId = room.RoomId;
        ConversationRoomItem latest = room;
        bool failed = false;
        try
        {
            while (true)
            {
                ConversationRoomItem held = this.HeldOr(latest);
                Changes sent = _pending[roomId];
                ConversationRoomItem wanted = sent.ApplyTo(held);
                if (wanted == held)
                {
                    break;
                }

                OpStatus status = await SaveCall.RunAsync(
                    () => _session.UpdateRoomManagementAsync(
                        roomId,
                        wanted.MemberPermissions & RoomMemberPermissions.All,
                        wanted.HighlightAdminMessages,
                        wanted.AllowNewMemberHistory,
                        wanted.DisappearingSeconds),
                    OpStatus.Unavailable).ConfigureAwait(true);

                if (status == OpStatus.Ok)
                {
                    _pending[roomId] = _pending[roomId].Without(sent);
                    latest = sent.ApplyTo(this.HeldOr(latest));
                    _applyRoom(latest);
                }
                else
                {
                    // A call that failed at once must not put the switch back while the binding is still writing it.
                    await Task.Yield();
                    ConversationRoomItem now = this.HeldOr(latest);
                    if (_pending[roomId].ApplyTo(now) == sent.ApplyTo(now))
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
                this.Show(this.HeldOr(latest));
                this.SaveFailed = failed;
            }
        }
    }

    private ConversationRoomItem HeldOr(ConversationRoomItem fallback) => _findRoom(fallback.RoomId) ?? fallback;

    // Changed names the permission switches the user changed and Granted the wanted value of each; null is untouched.
    private readonly record struct Changes(
        RoomMemberPermissions Changed,
        RoomMemberPermissions Granted,
        bool? HighlightAdminMessages,
        bool? AllowNewMemberHistory)
    {
        internal static Changes Of(RoomMemberPermissions permission, bool granted)
            => new(permission, granted ? permission : RoomMemberPermissions.None, null, null);

        internal Changes With(Changes newer)
            => new(
                this.Changed | newer.Changed,
                (this.Granted & ~newer.Changed) | newer.Granted,
                newer.HighlightAdminMessages ?? this.HighlightAdminMessages,
                newer.AllowNewMemberHistory ?? this.AllowNewMemberHistory);

        // Drops what the saved call carried; a switch pressed to another value since then stays.
        internal Changes Without(Changes saved)
        {
            RoomMemberPermissions done = saved.Changed & ~(this.Granted ^ saved.Granted);
            return new(
                this.Changed & ~done,
                this.Granted & ~done,
                this.HighlightAdminMessages == saved.HighlightAdminMessages ? null : this.HighlightAdminMessages,
                this.AllowNewMemberHistory == saved.AllowNewMemberHistory ? null : this.AllowNewMemberHistory);
        }

        internal ConversationRoomItem ApplyTo(ConversationRoomItem room)
            => room with
            {
                MemberPermissions = (room.MemberPermissions & ~this.Changed) | this.Granted,
                HighlightAdminMessages = this.HighlightAdminMessages ?? room.HighlightAdminMessages,
                AllowNewMemberHistory = this.AllowNewMemberHistory ?? room.AllowNewMemberHistory,
            };
    }
}
