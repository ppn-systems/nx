// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Rooms.Board;

/// <summary>Group and 1-1 board of the active room: notes and reminders.</summary>
public sealed partial class RoomBoardViewModel : ObservableObject
{
    private readonly IRoomBoardWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;

    // The room the typed item was written for.
    private Guid _draftFor;

    // The stored item the form changes, or none while it writes a new one.
    private RoomBoardEntryItem? _editing;

    /// <summary>Creates the board over the active-room context.</summary>
    public RoomBoardViewModel(
        IRoomBoardWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        IActiveRoomContext room)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        _session = session;
        _loc = localization;
        _time = time;
        _room = room;
        this.Notice = new ActionNotice(localization);
        this.Due = new ReminderTimeViewModel(time, localization);
    }

    /// <summary>Why an item was not stored or deleted.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Date and time of the typed reminder.</summary>
    public ReminderTimeViewModel Due { get; }

    /// <summary>True while the form changes a stored item.</summary>
    public bool IsEditing => _editing is not null;

    /// <summary>Notes and reminders rendered in the <c>&lt; Board</c> sub-pane.</summary>
    public ObservableRangeList<RoomBoardEntryViewModel> Items { get; } = [];

    /// <summary>New board item title input.</summary>
    [ObservableProperty]
    public partial string NewItemTitle { get; set; } = string.Empty;

    /// <summary>New board item content input.</summary>
    [ObservableProperty]
    public partial string NewItemContent { get; set; } = string.Empty;

    /// <summary>True when creating a reminder instead of a note.</summary>
    [ObservableProperty]
    public partial bool NewItemIsReminder { get; set; }

    /// <summary>Reloads the board entries of the given room from the session.</summary>
    public async Task ReloadAsync(Guid roomId, CancellationToken ct = default)
    {
        IReadOnlyList<RoomBoardEntryItem> items = await _session.LoadRoomBoardItemsAsync(roomId, ct).ConfigureAwait(true);

        // Another room is on screen by now: its board stays.
        if (_room.ActiveRoomId != Guid.Empty && _room.ActiveRoomId != roomId)
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        List<RoomBoardEntryViewModel> vms = new(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            RoomBoardEntryItem item = items[i];
            vms.Add(new RoomBoardEntryViewModel(
                item.ItemId,
                item.Title,
                item.Content,
                item.AuthorName,
                RelativeTimeFormatter.FormatShort(item.UpdatedAtUtc, now, _loc),
                id => this.DeleteItemAsync(roomId, id),
                () => this.Edit(item),
                item is { Kind: RoomBoardItemKind.Reminder, DueAtUtc: { } due } ? ReminderTimeViewModel.Text(due, _time, _loc) : string.Empty,
                item.Kind == RoomBoardItemKind.Reminder && item.DueAtUtc <= now));
        }

        this.Items.ReplaceAll(vms);
    }

    /// <summary>Drops the typed item: another room takes the place of the one it was written for.</summary>
    internal void DropDraft()
    {
        // Leaving the room ends an edit, also one whose fields were emptied.
        if (_draftFor != _room.ActiveRoomId || (_editing is { } edited && edited.RoomId != _room.ActiveRoomId))
        {
            this.ClearForm();
        }
    }

    /// <summary>Reads a stored board again: a board that cannot be read is not a refused change.</summary>
    internal async Task ReloadStoredAsync(Guid roomId)
        => _ = await SessionCallGuard
            .RunAsync(
                async () =>
                {
                    await this.ReloadAsync(roomId).ConfigureAwait(true);
                    return true;
                },
                false)
            .ConfigureAwait(true);

    // Puts a stored item into the form.
    private void Edit(RoomBoardEntryItem item)
    {
        if (_room.ActiveRoomId != item.RoomId)
        {
            return;
        }

        this.Notice.Clear();
        this.SetEditing(item);
        _draftFor = item.RoomId;
        this.NewItemTitle = item.Title;
        this.NewItemContent = item.Content;
        this.NewItemIsReminder = item.Kind == RoomBoardItemKind.Reminder;
        if (item is { Kind: RoomBoardItemKind.Reminder, DueAtUtc: { } due })
        {
            this.Due.Load(due);
        }
    }

    [RelayCommand]
    private void CancelEdit()
    {
        this.Notice.Clear();
        this.ClearForm();
    }

    private void ClearForm()
    {
        this.SetEditing(null);
        this.NewItemTitle = string.Empty;
        this.NewItemContent = string.Empty;
        this.NewItemIsReminder = false;
    }

    private void SetEditing(RoomBoardEntryItem? item)
    {
        _editing = item;
        this.OnPropertyChanged(nameof(this.IsEditing));
    }

    partial void OnNewItemIsReminderChanged(bool value)
    {
        if (value)
        {
            this.Due.Preset();
        }
    }

    partial void OnNewItemTitleChanged(string value) => this.NoteDraftRoom();

    partial void OnNewItemContentChanged(string value) => this.NoteDraftRoom();

    private void NoteDraftRoom()
    {
        if (string.IsNullOrEmpty(this.NewItemTitle) && string.IsNullOrEmpty(this.NewItemContent))
        {
            _draftFor = Guid.Empty;
        }
        else if (_draftFor == Guid.Empty)
        {
            _draftFor = _room.ActiveRoomId;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CreateAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        string title = (this.NewItemTitle ?? string.Empty).Trim();
        string content = (this.NewItemContent ?? string.Empty).Trim();
        if (room is null or { Section: WorkspaceSection.Omnichannel } || (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(content)))
        {
            return;
        }

        if (_draftFor != room.RoomId)
        {
            this.DropDraft();
            return;
        }

        if (title.Length == 0)
        {
            this.Notice.Show(_loc.Get("BoardTitleRequired"));
            return;
        }

        RoomBoardItemKind kind = this.NewItemIsReminder ? RoomBoardItemKind.Reminder : RoomBoardItemKind.Note;
        DateTimeOffset? dueAt = null;
        if (this.NewItemIsReminder)
        {
            if (!this.Due.TryRead(out DateTimeOffset due, out string refusal))
            {
                this.Notice.Show(refusal);
                return;
            }

            dueAt = due;
        }

        RoomBoardEntryItem? edited = _editing;
        (bool done, _) = await this.Notice
            .RunAsync(
                () => _session.UpsertRoomBoardItemAsync(edited?.ItemId ?? Guid.Empty, room.RoomId, kind, title, content, dueAt, edited?.IsPinned ?? true),
                static reply => reply.Status == OpStatus.Ok && reply.Item is null ? OpStatus.Fault : reply.Status,
                status => BoardRefusal.Text(_loc, status))
            .ConfigureAwait(true);

        if (!done)
        {
            return;
        }

        // The stored draft goes, whichever room is open now; one typed over it meanwhile stays.
        bool isUntouched = string.Equals((this.NewItemTitle ?? string.Empty).Trim(), title, StringComparison.Ordinal)
            && string.Equals((this.NewItemContent ?? string.Empty).Trim(), content, StringComparison.Ordinal);
        if (ReferenceEquals(_editing, edited))
        {
            this.SetEditing(null);
        }

        if (isUntouched)
        {
            this.NewItemTitle = string.Empty;
            this.NewItemContent = string.Empty;
            if (edited is not null)
            {
                this.NewItemIsReminder = false;
            }
            else if (this.NewItemIsReminder)
            {
                this.Due.Preset();
            }
        }

        if (_room.ActiveRoomId == room.RoomId)
        {
            await this.ReloadStoredAsync(room.RoomId).ConfigureAwait(true);
        }
    }

    private async Task DeleteItemAsync(Guid roomId, Guid itemId)
    {
        // Nothing is on screen, so there is nothing to delete from.
        if (_room.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        if (await this.Notice.RunAsync(() => _session.DeleteRoomBoardItemAsync(roomId, itemId)).ConfigureAwait(true))
        {
            if (_editing?.ItemId == itemId)
            {
                this.ClearForm();
            }

            if (_room.ActiveRoomId == roomId)
            {
                await this.ReloadStoredAsync(roomId).ConfigureAwait(true);
            }
        }
    }
}
