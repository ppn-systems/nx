// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>One selectable disappearing-message interval of <see cref="RoomDisappearingViewModel"/>.</summary>
public sealed partial class DisappearingOptionViewModel : ObservableObject
{
    /// <summary>Creates an option.</summary>
    public DisappearingOptionViewModel(int seconds, string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        this.Seconds = seconds;
        this.Label = label;
    }

    /// <summary>Interval in seconds (<c>0</c> = never).</summary>
    public int Seconds { get; }

    /// <summary>Localized label.</summary>
    public string Label { get; }

    /// <summary>True when this option is the one currently chosen in the modal.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Disappearing-message timer modal of the internal room it was opened for: radio list with cancel / confirm.</summary>
public sealed partial class RoomDisappearingViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly IActiveRoomContext _room;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly Func<Guid, int, Task<bool>> _commit;
    private Guid _roomId;

    // Changes on every open and close, so a late answer never closes or edits a later dialog.
    private int _dialog;

    /// <summary>Creates the modal over the active-room context.</summary>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="room">Read-only view of the active room.</param>
    /// <param name="findRoom">The room as the host holds it now; null when it is not listed.</param>
    /// <param name="commit">Stores the chosen interval of a room; returns true when the server accepted it.</param>
    public RoomDisappearingViewModel(LocalizationService localization, IActiveRoomContext room, Func<Guid, ConversationRoomItem?> findRoom, Func<Guid, int, Task<bool>> commit)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(commit);
        _loc = localization;
        _room = room;
        _findRoom = findRoom;
        _commit = commit;
        this.Options =
        [
            new DisappearingOptionViewModel(0, localization.DisappearingNeverOption),
            new DisappearingOptionViewModel(86400, localization.Disappearing1DayOption),
            new DisappearingOptionViewModel(604800, localization.Disappearing7DaysOption),
            new DisappearingOptionViewModel(2592000, localization.Disappearing30DaysOption),
        ];
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>The four intervals the server accepts.</summary>
    public System.Collections.Generic.IReadOnlyList<DisappearingOptionViewModel> Options { get; }

    /// <summary>True when the modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True after a save failed although the dialog had been closed.</summary>
    [ObservableProperty]
    public partial bool IsLateFailureVisible { get; set; }

    [RelayCommand]
    private void DismissLateFailure() => this.IsLateFailureVisible = false;

    /// <summary>True after the last choice was not saved.</summary>
    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    /// <summary>Interval currently chosen in the modal.</summary>
    [ObservableProperty]
    public partial int SelectedSeconds { get; set; }

    [RelayCommand]
    private void Open()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || _room.IsOmnichannelRoom)
        {
            return;
        }

        this.SaveFailed = false;
        this.IsLateFailureVisible = false;
        this.ApplySelection(room.DisappearingSeconds);
        _roomId = room.RoomId;
        _dialog++;
        this.IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        _dialog++;
        this.IsOpen = false;
    }

    [RelayCommand]
    private void Select(int seconds) => this.ApplySelection(seconds, ignoreUnknown: true);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync()
    {
        Guid roomId = _roomId;
        ConversationRoomItem? room = _findRoom(roomId);
        int seconds = this.SelectedSeconds;
        if (room is null)
        {
            this.SaveFailed = true;
            return;
        }

        if (seconds == room.DisappearingSeconds)
        {
            this.IsOpen = false;
            return;
        }

        int dialog = _dialog;
        this.SaveFailed = false;
        bool saved = await SaveCall.RunAsync(() => _commit(roomId, seconds), false).ConfigureAwait(true);
        if (dialog != _dialog)
        {
            this.IsLateFailureVisible = !saved;
            return;
        }

        if (saved)
        {
            this.IsOpen = false;
            return;
        }

        this.SaveFailed = true;
        this.ApplySelection(room.DisappearingSeconds);
    }

    private void ApplySelection(int seconds, bool ignoreUnknown = false)
    {
        bool known = false;
        for (int i = 0; i < this.Options.Count; i++)
        {
            known |= this.Options[i].Seconds == seconds;
        }

        if (!known)
        {
            if (ignoreUnknown)
            {
                return;
            }

            seconds = 0;
        }

        this.SelectedSeconds = seconds;
        for (int i = 0; i < this.Options.Count; i++)
        {
            this.Options[i].IsSelected = this.Options[i].Seconds == seconds;
        }
    }
}
