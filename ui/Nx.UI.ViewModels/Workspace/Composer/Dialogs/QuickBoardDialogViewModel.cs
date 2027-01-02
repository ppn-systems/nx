// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Rooms.Board;

namespace Nx.UI.ViewModels.Workspace.Composer.Dialogs;

/// <summary>Composer-tool dialog that creates a pinned quick reminder or note on the room board and announces it.</summary>
public sealed partial class QuickBoardDialogViewModel : ObservableObject
{
    private readonly IRoomBoardWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly Func<bool> _isComposerVisible;
    private readonly Action _closeMobileTools;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly Func<Guid, Task> _reloadBoard;
    private readonly Func<Func<string, Task>> _bindPost;
    private Guid _openedFor;
    private Func<string, Task>? _post;

    /// <summary>Creates the dialog over the active-room context and the host callbacks.</summary>
    public QuickBoardDialogViewModel(
        IRoomBoardWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        IActiveRoomContext room,
        Func<Guid, ConversationRoomItem?> findRoom,
        Func<bool> isComposerVisible,
        Action closeMobileTools,
        Func<Guid, Task> reloadBoard,
        Func<Func<string, Task>> bindPost)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(isComposerVisible);
        ArgumentNullException.ThrowIfNull(closeMobileTools);
        ArgumentNullException.ThrowIfNull(reloadBoard);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(bindPost);
        _session = session;
        _loc = localization;
        _time = time;
        _room = room;
        _isComposerVisible = isComposerVisible;
        _closeMobileTools = closeMobileTools;
        _reloadBoard = reloadBoard;
        _findRoom = findRoom;
        _bindPost = bindPost;
        this.Notice = new ActionNotice(localization);
        this.Due = new ReminderTimeViewModel(time, localization);
    }

    /// <summary>Why the item was not stored.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Date and time of a reminder.</summary>
    public ReminderTimeViewModel Due { get; }

    /// <summary>True while the dialog is shown.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True for a reminder, false for a note.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DialogTitle))]
    public partial bool IsReminder { get; set; }

    /// <summary>Item title input.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>Item content input.</summary>
    [ObservableProperty]
    public partial string Content { get; set; } = string.Empty;

    /// <summary>Localized dialog heading for the current kind.</summary>
    public string DialogTitle => this.IsReminder ? _loc.BoardQuickReminderTitle : _loc.BoardQuickNoteTitle;

    /// <summary>Opens the dialog as a reminder form.</summary>
    [RelayCommand]
    private void OpenReminder()
    {
        if (!_isComposerVisible() || _room.IsOmnichannelRoom)
        {
            return;
        }

        _closeMobileTools();
        this.IsReminder = true;
        this.Due.Preset();
        this.Title = string.Empty;
        this.Content = string.Empty;
        this.Notice.Clear();
        this.KeepTarget();
        this.IsOpen = true;
    }

    /// <summary>Opens the dialog as a note form.</summary>
    [RelayCommand]
    private void OpenNote()
    {
        if (!_isComposerVisible() || _room.IsOmnichannelRoom)
        {
            return;
        }

        _closeMobileTools();
        this.IsReminder = false;
        this.Title = string.Empty;
        this.Content = string.Empty;
        this.Notice.Clear();
        this.KeepTarget();
        this.IsOpen = true;
    }

    private void KeepTarget()
    {
        _openedFor = _room.ActiveRoomId;
        _post = _bindPost();
    }

    /// <summary>Hides the dialog.</summary>
    [RelayCommand]
    private void Close()
    {
        this.Notice.Clear();
        this.IsOpen = false;
    }

    /// <summary>Creates the board item and announces it in the room.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync()
    {
        Guid roomId = _openedFor;
        Func<string, Task>? post = _post;
        string title = (this.Title ?? string.Empty).Trim();
        string content = (this.Content ?? string.Empty).Trim();
        if (roomId == Guid.Empty || post is null || (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(content)))
        {
            return;
        }

        if (_findRoom(roomId) is not { IsOverseeReadOnly: false } room || !RoomPostingRule.MayPost(room))
        {
            _ = await this.Notice.RunAsync(static () => Task.FromResult(OpStatus.Forbidden)).ConfigureAwait(true);
            return;
        }

        Nx.Contracts.Chat.Board.RoomBoardItemKind kind = this.IsReminder
            ? Contracts.Chat.Board.RoomBoardItemKind.Reminder
            : Contracts.Chat.Board.RoomBoardItemKind.Note;
        if (title.Length == 0)
        {
            this.Notice.Show(_loc.BoardTitleRequired);
            return;
        }

        DateTimeOffset? dueAt = null;
        if (this.IsReminder)
        {
            if (!this.Due.TryRead(out DateTimeOffset due, out string refusal))
            {
                this.Notice.Show(refusal);
                return;
            }

            dueAt = due;
        }

        int turn = this.Notice.Turn;
        (bool done, _) = await this.Notice
            .RunAsync(
                () => _session.UpsertRoomBoardItemAsync(Guid.Empty, room.RoomId, kind, title, content, dueAt, isPinned: true),
                static reply => reply.Status == OpStatus.Ok && reply.Item is null ? OpStatus.Fault : reply.Status,
                status => BoardRefusal.Text(_loc, status))
            .ConfigureAwait(true);
        if (!done)
        {
            return;
        }

        if (turn == this.Notice.Turn)
        {
            this.IsOpen = false;
        }

        _ = await SessionCallGuard
            .RunAsync(
                async () =>
                {
                    await _reloadBoard(room.RoomId).ConfigureAwait(true);
                    return true;
                },
                false)
            .ConfigureAwait(true);

        // The announcement goes where the item went, whichever room is open now.
        string summary = string.IsNullOrEmpty(content) ? title : $"{title} — {content}";
        if (dueAt is { } at)
        {
            summary = _loc.Format(nameof(LocalizationService.BoardReminderPostFormat), summary, ReminderTimeViewModel.Text(at, _time, _loc));
        }

        await post(summary).ConfigureAwait(true);
    }
}
