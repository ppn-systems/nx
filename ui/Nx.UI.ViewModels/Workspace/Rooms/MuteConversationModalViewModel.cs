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

/// <summary>Mute Conversation duration modal of the room it was opened for, and the unmute shortcut of the active room or of a row.</summary>
public sealed partial class MuteConversationModalViewModel : RoomDialogViewModel
{
    private readonly IWorkspaceSession _session;
    private readonly TimeProvider _time;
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
        : base(localization, room, findRoom)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(applyMuteChange);
        _session = session;
        _time = time;
        _applyMuteChange = applyMuteChange;
    }

    /// <summary>Selected mute duration index (<c>0</c>=1h, <c>1</c>=4h, <c>2</c>=8AM, <c>3</c>=Until on).</summary>
    [ObservableProperty]
    public partial int SelectedOptionIndex { get; set; }

    [RelayCommand]
    private Task OpenOrUnmuteAsync() => this.OpenOrUnmuteRoomOfAsync(this.Room.ActiveRoom);

    // From a row of the list: the room of the row, which need not be the open one.
    [RelayCommand]
    private Task OpenOrUnmuteRowAsync(Guid roomId) => this.OpenOrUnmuteRoomOfAsync(this.FindRoom(roomId));

    private async Task OpenOrUnmuteRoomOfAsync(ConversationRoomItem? room)
    {
        if (room is null)
        {
            return;
        }

        if (RoomMuteState.IsActive(room, _time.GetUtcNow()))
        {
            OpStatus status = await this
                .SaveAsync(() => _session.SetRoomPreferenceAsync(room.RoomId, room.IsPinned, 0L, room.IsHidden), OpStatus.Unavailable)
                .ConfigureAwait(true);

            if (status != OpStatus.Ok)
            {
                // A row of another room has nowhere to say it: the dialog of that room opens and says it.
                if (!this.IsOnScreen(room.RoomId))
                {
                    this.SelectedOptionIndex = 0;
                    this.Show(room.RoomId);
                }

                this.SaveFailed = true;
            }
            else if (this.FindRoom(room.RoomId) is { } unmuted)
            {
                _applyMuteChange(unmuted with { MutedUntilUtc = null, IsMuted = false });
            }

            return;
        }

        this.SaveFailed = false;
        this.SelectedOptionIndex = 0;
        this.Show(room.RoomId);
    }

    [RelayCommand]
    private void SelectOption(int index) => this.SelectedOptionIndex = index;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync()
    {
        Guid roomId = this.RoomId;
        ConversationRoomItem? room = this.RoomToSave();
        if (room is null)
        {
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

        int opening = this.Opening;
        OpStatus status = await this
            .SaveAsync(() => _session.SetRoomPreferenceAsync(roomId, room.IsPinned, mutedUntilMs, room.IsHidden), OpStatus.Unavailable)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            if (this.FindRoom(roomId) is { } muted)
            {
                _applyMuteChange(muted with { MutedUntilUtc = mutedUntilUtc, IsMuted = true });
            }

            if (opening == this.Opening)
            {
                this.IsOpen = false;
            }
        }
        else
        {
            this.SaveFailed = opening == this.Opening || this.IsOnScreen(roomId);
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
