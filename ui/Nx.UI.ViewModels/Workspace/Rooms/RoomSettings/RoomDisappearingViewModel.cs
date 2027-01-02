// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;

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

    /// <summary>True when this option is the one currently chosen in the dialog.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Disappearing-message timer dialog of the internal room it was opened for: radio list with cancel / confirm.</summary>
public sealed partial class RoomDisappearingViewModel : RoomDialogViewModel
{
    private readonly Func<Guid, int, Task<bool>> _commit;
    /// <summary>Creates the dialog over the active-room context.</summary>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="room">Read-only view of the active room.</param>
    /// <param name="findRoom">The room as the host holds it now; null when it is not listed.</param>
    /// <param name="commit">Stores the chosen interval of a room; returns true when the server accepted it.</param>
    public RoomDisappearingViewModel(LocalizationService localization, IActiveRoomContext room, Func<Guid, ConversationRoomItem?> findRoom, Func<Guid, int, Task<bool>> commit)
        : base(localization, room, findRoom)
    {
        ArgumentNullException.ThrowIfNull(commit);
        _commit = commit;
        this.Options =
        [
            new DisappearingOptionViewModel(0, localization.DisappearingNeverOption),
            new DisappearingOptionViewModel(86400, localization.Disappearing1DayOption),
            new DisappearingOptionViewModel(604800, localization.Disappearing7DaysOption),
            new DisappearingOptionViewModel(2592000, localization.Disappearing30DaysOption),
        ];
    }

    /// <summary>The four intervals the server accepts.</summary>
    public System.Collections.Generic.IReadOnlyList<DisappearingOptionViewModel> Options { get; }

    /// <summary>
    /// Raised with what to say when a save failed although the dialog that asked for it had been closed; an empty
    /// sentence takes back what was said before.
    /// </summary>
    internal event Action<string>? Late;

    /// <summary>Interval currently chosen in the dialog.</summary>
    [ObservableProperty]
    public partial int SelectedSeconds { get; set; }

    [RelayCommand]
    private void Open()
    {
        ConversationRoomItem? room = this.Room.ActiveRoom;
        if (room is null || this.Room.IsOmnichannelRoom)
        {
            return;
        }

        this.SaveFailed = false;
        this.Late?.Invoke(string.Empty);
        this.ApplySelection(room.DisappearingSeconds);
        this.Show(room.RoomId);
    }

    [RelayCommand]
    private void Select(int seconds) => this.ApplySelection(seconds, ignoreUnknown: true);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync()
    {
        Guid roomId = this.RoomId;
        ConversationRoomItem? room = this.RoomToSave();
        int seconds = this.SelectedSeconds;
        if (room is null)
        {
            return;
        }

        if (seconds == room.DisappearingSeconds)
        {
            this.IsOpen = false;
            return;
        }

        int opening = this.Opening;
        bool saved = await this.SaveAsync(() => _commit(roomId, seconds), false).ConfigureAwait(true);
        if (opening != this.Opening)
        {
            this.Late?.Invoke(saved ? string.Empty : this.L.SaveFailedNotice);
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
