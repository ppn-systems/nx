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
using Nx.UI.Core.Services;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Room actions of the details drawer: pin, hide, disappearing messages, clear history, leave and delete.</summary>
public sealed partial class RoomActionsViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly Func<bool> _canManage;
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
        ArgumentNullException.ThrowIfNull(applyRoom);
        ArgumentNullException.ThrowIfNull(refreshConversationList);
        ArgumentNullException.ThrowIfNull(historyCleared);
        ArgumentNullException.ThrowIfNull(removeFromList);
        _session = session;
        _loc = localization;
        _time = time;
        _room = room;
        _findRoom = findRoom;
        _canManage = canManage;
        _applyRoom = applyRoom;
        _refreshConversationList = refreshConversationList;
        _historyCleared = historyCleared;
        _removeFromList = removeFromList;
        this.Notice = new ActionNotice(localization);
        this.NotifyLevel = new RoomNotifyLevelViewModel(session, localization, room, findRoom, applyRoom, refreshConversationList);
        this.Disappearing = new RoomDisappearingViewModel(localization, room, findRoom, this.CommitDisappearingAsync);
        this.SharingBlocked = new RoomSharingBlockedViewModel(session, localization, room, canManage, callerIsOrganizationAdmin, applyRoom);
    }

    /// <summary>Why clear history, leave or delete was not done.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Per-room notification level modal.</summary>
    public RoomNotifyLevelViewModel NotifyLevel { get; }

    /// <summary>"Block sharing" privacy toggle row.</summary>
    public RoomSharingBlockedViewModel SharingBlocked { get; }

    /// <summary>Disappearing-message timer modal.</summary>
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

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Removes every "not saved" notice of the previously shown room.</summary>
    internal void ForgetSaveFailures()
    {
        this.Notice.Clear();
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

        OpStatus status = await SaveCall.RunAsync(
            () => _session.UpdateRoomManagementAsync(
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
        OpStatus status = await SaveCall
            .RunAsync(() => _session.SetRoomPreferenceAsync(room.RoomId, isPinned, mutedUntilMs, isHidden), OpStatus.Unavailable)
            .ConfigureAwait(true);
        return status == OpStatus.Ok;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ClearHistoryAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null)
        {
            return;
        }

        if (await this.Notice.RunAsync(() => _session.ClearRoomHistoryAsync(room.RoomId, room.LastSeq)).ConfigureAwait(true))
        {
            _historyCleared(room);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task LeaveAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || room.Kind == ConversationKind.Direct)
        {
            return;
        }

        if (await this.Notice.RunAsync(() => _session.LeaveRoomAsync(room.RoomId)).ConfigureAwait(true))
        {
            await _removeFromList(room.RoomId).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task DeleteAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || !_canManage())
        {
            return;
        }

        if (await this.Notice.RunAsync(() => _session.DeleteRoomAsync(room.RoomId)).ConfigureAwait(true))
        {
            await _removeFromList(room.RoomId).ConfigureAwait(true);
        }
    }
}
