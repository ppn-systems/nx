// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;

namespace Nx.UI.ViewModels.Workspace.Rooms.Details;

/// <summary>Room actions of the details drawer: pin, hide, disappearing messages, clear history, leave and delete.</summary>
public sealed partial class RoomActionsViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly Func<bool> _callerIsOrganizationAdmin;
    private readonly Func<bool> _otherOwnerKnown;
    private readonly Action<ConversationRoomItem> _applyRoom;
    private readonly Action _refreshConversationList;
    private readonly Action<ConversationRoomItem> _historyCleared;
    private readonly Func<Guid, Task> _removeFromList;

    /// <summary>Creates the actions over the active-room context and the host callbacks.</summary>
    public RoomActionsViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        IActiveRoomContext room,
        Func<Guid, ConversationRoomItem?> findRoom,
        Func<bool> canManage,
        Func<bool> callerIsOrganizationAdmin,
        Func<bool> otherOwnerKnown,
        Action<ConversationRoomItem> applyRoom,
        Action refreshConversationList,
        Action<ConversationRoomItem> historyCleared,
        Func<Guid, Task> removeFromList)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(canManage);
        ArgumentNullException.ThrowIfNull(callerIsOrganizationAdmin);
        ArgumentNullException.ThrowIfNull(otherOwnerKnown);
        ArgumentNullException.ThrowIfNull(applyRoom);
        ArgumentNullException.ThrowIfNull(refreshConversationList);
        ArgumentNullException.ThrowIfNull(historyCleared);
        ArgumentNullException.ThrowIfNull(removeFromList);
        _session = session;
        _loc = localization;
        _time = time;
        _room = room;
        _findRoom = findRoom;
        _callerIsOrganizationAdmin = callerIsOrganizationAdmin;
        _otherOwnerKnown = otherOwnerKnown;
        _applyRoom = applyRoom;
        _refreshConversationList = refreshConversationList;
        _historyCleared = historyCleared;
        _removeFromList = removeFromList;
        this.Confirmation = new DangerConfirmViewModel(localization);
        this.NotifyLevel = new RoomNotifyLevelViewModel(session.RoomPreferences, localization, room, findRoom, applyRoom, refreshConversationList);
        this.Disappearing = new RoomDisappearingViewModel(localization, room, findRoom, this.CommitDisappearingAsync);
        this.SharingBlocked = new RoomSharingBlockedViewModel(session.RoomManagement, localization, room, canManage, callerIsOrganizationAdmin, applyRoom);
    }

    /// <summary>The question asked before clear history, leave or dissolve.</summary>
    public DangerConfirmViewModel Confirmation { get; }

    /// <summary>
    /// True when the open group can be left. The server refuses it for the room of a class, campus or team.
    /// </summary>
    public bool CanLeave => _room.ActiveRoom is { } room && CanLeaveRoom(room);

    /// <summary>
    /// True when the server lets the member dissolve the open group, by what the client holds: the owner of the room or
    /// an organization administrator, never a direct room, a unit's room or a closed one.
    /// </summary>
    public bool CanDissolve => _room.ActiveRoom is { } room && this.CanDissolveRoom(room);

    /// <summary>Per-room notification level dialog.</summary>
    public RoomNotifyLevelViewModel NotifyLevel { get; }

    /// <summary>"Block sharing" privacy toggle row.</summary>
    public RoomSharingBlockedViewModel SharingBlocked { get; }

    /// <summary>Disappearing-message timer dialog.</summary>
    public RoomDisappearingViewModel Disappearing { get; }

    /// <summary>True when the active room is pinned in the sidebar.</summary>
    [ObservableProperty]
    public partial bool IsPinned { get; set; }

    /// <summary>True when the active room is hidden from the default sidebar list.</summary>
    [ObservableProperty]
    public partial bool IsHidden { get; set; }

    /// <summary>True after pin or unpin was not saved.</summary>
    [ObservableProperty]
    public partial bool PinSaveFailed { get; set; }

    /// <summary>True after hide or unhide was not saved.</summary>
    [ObservableProperty]
    public partial bool HideSaveFailed { get; set; }

    /// <summary>Removes every "not saved" notice of the previously shown room.</summary>
    internal void ForgetSaveFailures()
    {
        this.PinSaveFailed = false;
        this.HideSaveFailed = false;
        this.SharingBlocked.SaveFailed = false;
        this.NotifyLevel.SaveFailed = false;
    }

    /// <summary>Disappearing message interval in seconds (<c>0</c> = Never).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisappearingText))]
    public partial int DisappearingSeconds { get; set; }

    /// <summary>Localized disappearing messages label.</summary>
    public string DisappearingText => this.DisappearingSeconds switch
    {
        86400 => _loc.Disappearing1DayOption,
        604800 => _loc.Disappearing7DaysOption,
        2592000 => _loc.Disappearing30DaysOption,
        _ => _loc.DisappearingNeverOption,
    };

    private async Task<bool> CommitDisappearingAsync(Guid roomId, int seconds)
    {
        ConversationRoomItem? room = _findRoom(roomId);
        if (room is null || seconds < 0)
        {
            return false;
        }

        OpStatus status = await SessionCallGuard.RunAsync(
            () => _session.RoomManagement.UpdateRoomManagementAsync(
                room.RoomId,
                room.MemberPermissions,
                room.HighlightAdminMessages,
                room.AllowNewMemberHistory,
                seconds),
            OpStatus.Unavailable).ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            ConversationRoomItem current = this.HeldOr(room);
            _applyRoom(current with { DisappearingSeconds = seconds });
            if (_room.ActiveRoom?.RoomId == room.RoomId)
            {
                this.DisappearingSeconds = seconds;
            }
        }

        return status == OpStatus.Ok;
    }

    private ConversationRoomItem HeldOr(ConversationRoomItem fallback) => _findRoom(fallback.RoomId) ?? fallback;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task TogglePinAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null)
        {
            return;
        }

        bool nextPinned = !room.IsPinned;
        this.PinSaveFailed = false;
        bool saved = await this.SavePreferenceAsync(room, nextPinned, room.IsHidden).ConfigureAwait(true);
        if (saved)
        {
            _applyRoom(this.HeldOr(room) with { IsPinned = nextPinned });
        }

        if (_room.ActiveRoom?.RoomId == room.RoomId)
        {
            this.IsPinned = saved ? nextPinned : this.HeldOr(room).IsPinned;
            this.PinSaveFailed = !saved;
        }

        if (saved)
        {
            _refreshConversationList();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ToggleHideAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null)
        {
            return;
        }

        bool nextHidden = !room.IsHidden;

        // The check box already shows the new value; holding it here lets a failure put it back.
        this.IsHidden = nextHidden;
        this.HideSaveFailed = false;
        bool saved = await this.SavePreferenceAsync(room, room.IsPinned, nextHidden).ConfigureAwait(true);
        if (saved)
        {
            _applyRoom(this.HeldOr(room) with { IsHidden = nextHidden });
        }

        if (_room.ActiveRoom?.RoomId == room.RoomId)
        {
            this.IsHidden = saved ? nextHidden : this.HeldOr(room).IsHidden;
            this.HideSaveFailed = !saved;
        }

        if (saved)
        {
            _refreshConversationList();
        }
    }

    private async Task<bool> SavePreferenceAsync(ConversationRoomItem room, bool isPinned, bool isHidden)
    {
        long mutedUntilMs = RoomMuteState.ToWireUnixMs(room, _time.GetUtcNow());
        OpStatus status = await SessionCallGuard
            .RunAsync(() => _session.SetRoomPreferenceAsync(room.RoomId, isPinned, mutedUntilMs, isHidden), OpStatus.Unavailable)
            .ConfigureAwait(true);
        return status == OpStatus.Ok;
    }

    /// <summary>Raises <see cref="CanLeave"/> and <see cref="CanDissolve"/>: the room or the caller's rights changed.</summary>
    internal void RefreshDangerRights()
    {
        this.OnPropertyChanged(nameof(this.CanLeave));
        this.OnPropertyChanged(nameof(this.CanDissolve));
    }

    private static bool CanLeaveRoom(ConversationRoomItem room)
        => room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel
            && room.ManagedUnitKind == OrganizationUnitKind.None;

    private bool CanDissolveRoom(ConversationRoomItem room)
        => CanLeaveRoom(room)
            && room is { Section: WorkspaceSection.InternalChat, IsClosed: false, IsOverseeReadOnly: false }
            && (room.MyRole == RoomMemberRole.Owner || _callerIsOrganizationAdmin());

    [RelayCommand]
    private void ClearHistory()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null)
        {
            return;
        }

        // Up to the last message on screen now: what arrives while the question is open stays.
        this.Confirmation.AskClear(
            room,
            () => _session.RoomPreferences.ClearRoomHistoryAsync(room.RoomId, room.LastSeq),
            () =>
            {
                _historyCleared(room);
                return Task.CompletedTask;
            },
            this.EveryoneClearOf(room));
    }

    // Null when the server would not let the member clear for the others. A direct chat with oneself has no others.
    private EveryoneClear? EveryoneClearOf(ConversationRoomItem room)
    {
        bool direct = room.Kind == ConversationKind.Direct;
        bool allowed = room is { Section: WorkspaceSection.InternalChat, IsClosed: false, IsOverseeReadOnly: false }
            && room.Kind switch
            {
                ConversationKind.Direct => room.PeerMemberId != _session.Account.MemberId,
                ConversationKind.PublicChannel or ConversationKind.PrivateChannel
                    => room.MyRole == RoomMemberRole.Owner || _callerIsOrganizationAdmin(),
                ConversationKind.ExternalCustomer or _ => false,
            };
        return allowed
            ? new EveryoneClear(
                direct ? _loc.DangerClearBothChoice : _loc.DangerClearEveryoneChoice,
                _loc.Format(direct ? nameof(LocalizationService.DangerClearBothMessageFormat) : nameof(LocalizationService.DangerClearEveryoneMessageFormat), room.Title),
                () => _session.RoomPreferences.ClearRoomHistoryForEveryoneAsync(room.RoomId, room.LastSeq))
            : null;
    }

    [RelayCommand]
    private void Leave()
    {
        if (_room.ActiveRoom is { } room)
        {
            this.AskLeave(room, () => _removeFromList(room.RoomId));
        }
    }

    /// <summary>Asks before the member leaves <paramref name="room"/>, from the details pane or the group list.</summary>
    internal void AskLeave(ConversationRoomItem room, Func<Task> left)
    {
        if (!CanLeaveRoom(room))
        {
            return;
        }

        // The members are those of the open room only. Without them no other owner is known.
        bool leavesNoLeader = room.MyRole == RoomMemberRole.Owner
            && !(_room.ActiveRoom?.RoomId == room.RoomId && _otherOwnerKnown());
        this.Confirmation.AskLeave(room, leavesNoLeader, () => _session.RoomPreferences.LeaveRoomAsync(room.RoomId), left);
    }

    [RelayCommand]
    private void Delete()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || !this.CanDissolveRoom(room))
        {
            return;
        }

        this.Confirmation.AskDissolve(room, () => _session.RoomManagement.DeleteRoomAsync(room.RoomId), () => _removeFromList(room.RoomId));
    }
}
