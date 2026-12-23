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

/// <summary>Mute Conversation duration modal of the room it was opened for, and the unmute shortcut of the active room.</summary>
public sealed partial class MuteConversationModalViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private Guid _roomId;
    private readonly Action<ConversationRoomItem> _applyMuteChange;

    /// <summary>Initializes a new <see cref="MuteConversationModalViewModel"/>.</summary>
    /// <param name="session">Workspace session used to store the room preference.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="time">Clock used to compute the mute deadline.</param>
    /// <param name="room">Read-only view of the active room.</param>
    /// <param name="findRoom">The room as the host holds it now; null when it is not listed.</param>
    /// <param name="applyMuteChange">Invoked with the updated room after the server accepted the change.</param>
    public MuteConversationModalViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        IActiveRoomContext room,
        Func<Guid, ConversationRoomItem?> findRoom,
        Action<ConversationRoomItem> applyMuteChange)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(applyMuteChange);
        _session = session;
        _loc = localization;
        _time = time;
        ArgumentNullException.ThrowIfNull(findRoom);
        _room = room;
        _findRoom = findRoom;
        _applyMuteChange = applyMuteChange;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the Mute Conversation duration modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True after the last mute or unmute was not saved.</summary>
    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    // Changes on every open and close, so a late answer never closes a later dialog.
    private int _dialog;

    /// <summary>Selected mute duration index (<c>0</c>=1h, <c>1</c>=4h, <c>2</c>=8AM, <c>3</c>=Until on).</summary>
    [ObservableProperty]
    public partial int SelectedOptionIndex { get; set; }

    [RelayCommand]
    private async Task OpenOrUnmuteAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null)
        {
            return;
        }

        if (RoomMuteState.IsActive(room, _time.GetUtcNow()))
        {
            this.SaveFailed = false;
            OpStatus status = await SaveCall
                .RunAsync(() => _session.SetRoomPreferenceAsync(room.RoomId, room.IsPinned, 0L, room.IsHidden), OpStatus.Unavailable)
                .ConfigureAwait(true);

            if (status != OpStatus.Ok)
            {
                this.SaveFailed = _room.ActiveRoom?.RoomId == room.RoomId;
            }
            else if (_findRoom(room.RoomId) is { } unmuted)
            {
                _applyMuteChange(unmuted with { MutedUntilUtc = null, IsMuted = false });
            }

            return;
        }

        this.SaveFailed = false;
        this.SelectedOptionIndex = 0;
        _roomId = room.RoomId;
        _dialog++;
        this.IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        _dialog++;
        this.IsOpen = false;

        // A failure of another room's dialog must not stay behind on the room that is shown.
        if (_room.ActiveRoom?.RoomId != _roomId)
        {
            this.SaveFailed = false;
        }
    }

    [RelayCommand]
    private void SelectOption(int index) => this.SelectedOptionIndex = index;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync()
    {
        Guid roomId = _roomId;
        ConversationRoomItem? room = _findRoom(roomId);
        if (room is null)
        {
            this.SaveFailed = true;
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset mutedUntilUtc = this.SelectedOptionIndex switch
        {
            0 => now.AddHours(1),
            1 => now.AddHours(4),
            2 => ComputeNext8AmUtc(now),
            _ => DateTimeOffset.MaxValue,
        };
        long mutedUntilMs = this.SelectedOptionIndex == 3 ? -1L : mutedUntilUtc.ToUnixTimeMilliseconds();

        int dialog = _dialog;
        this.SaveFailed = false;
        OpStatus status = await SaveCall
            .RunAsync(() => _session.SetRoomPreferenceAsync(roomId, room.IsPinned, mutedUntilMs, room.IsHidden), OpStatus.Unavailable)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            if (_findRoom(roomId) is { } muted)
            {
                _applyMuteChange(muted with { MutedUntilUtc = mutedUntilUtc, IsMuted = true });
            }

            if (dialog == _dialog)
            {
                this.IsOpen = false;
            }
        }
        else
        {
            this.SaveFailed = dialog == _dialog || _room.ActiveRoom?.RoomId == roomId;
        }
    }

    private static DateTimeOffset ComputeNext8AmUtc(DateTimeOffset nowUtc)
    {
        DateTime local = nowUtc.ToLocalTime().DateTime;
        DateTime targetLocal = local.Hour < 8
            ? local.Date.AddHours(8)
            : local.Date.AddDays(1).AddHours(8);
        return new DateTimeOffset(targetLocal, TimeZoneInfo.Local.GetUtcOffset(targetLocal)).ToUniversalTime();
    }
}
