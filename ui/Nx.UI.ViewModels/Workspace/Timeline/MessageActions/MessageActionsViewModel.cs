// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>
/// State of the edit dialog and the recall confirmation of the timeline message menu. Neither action mutates the
/// local row: the server answer converges through the room timeline push (guarded by <c>ModSeq</c>).
/// </summary>
public sealed partial class MessageActionsViewModel : ObservableObject
{
    private readonly IChatMessageActionWorkspaceSession _session;
    private readonly IChannelMessageRecallWorkspaceSession _channelSession;
    private readonly LocalizationService _loc;
    private readonly Func<Guid> _activeRoomId;
    private readonly Func<Guid, bool> _isChannelRoom;
    private Guid _roomId;
    private Guid _targetId;
    private string _seed = string.Empty;

    // What was typed into an edit that was ended for the member, until that message is edited again. In memory only.
    private readonly Dictionary<Guid, string> _endedEdits = [];
    private int _noticeEpoch;

    /// <summary>Initializes the dialogs against <paramref name="session"/>.</summary>
    public MessageActionsViewModel(
        IChatMessageActionWorkspaceSession session,
        IChannelMessageRecallWorkspaceSession channelSession,
        LocalizationService loc,
        Func<Guid> activeRoomId,
        Func<Guid, bool> isChannelRoom)
    {
        _session = session;
        _channelSession = channelSession;
        _loc = loc;
        _activeRoomId = activeRoomId;
        _isChannelRoom = isChannelRoom;
        this.Attempt = new ActionNotice(loc);
    }

    // Its turn is the dialog on screen; a failure that arrives for an earlier one is raised to the workspace.
    internal ActionNotice Attempt { get; }

    /// <summary>True while the edit dialog is open.</summary>
    [ObservableProperty]
    public partial bool IsEditOpen { get; set; }

    /// <summary>True while the recall confirmation is open.</summary>
    [ObservableProperty]
    public partial bool IsRecallOpen { get; set; }

    /// <summary>Editable text of the message being edited.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveEditCommand))]
    public partial string EditDraft { get; set; } = string.Empty;

    /// <summary>True when the edited text (trimmed, as sent) fits the wire byte limit.</summary>
    public bool CanSaveEdit => ComposerLimits.EditBodyFits(this.EditDraft?.Trim());

    /// <summary>Localized failure notice of the last attempt; empty when none.</summary>
    [ObservableProperty]
    public partial string Error { get; set; } = string.Empty;

    /// <summary>Localized notice shown after a channel recall the provider has not confirmed yet; empty when none.</summary>
    [ObservableProperty]
    public partial string Notice { get; set; } = string.Empty;

    /// <summary>Opens the edit dialog seeded with the message's current text.</summary>
    public void BeginEdit(ChatMessageItem message)
    {
        ArgumentNullException.ThrowIfNull(message);
        this.Begin(message.MessageId);
        _seed = message.Body;
        this.EditDraft = _endedEdits.Remove(message.MessageId, out string? typed) ? typed : message.Body;
        this.IsEditOpen = true;
    }

    /// <summary>Raised while the edit dialog is still shown and about to be ended, so the View ends a composition into it.</summary>
    public event Action? EditClosing;

    // The member can no longer post in that room: its edit dialog goes, and the next edit starts with what was typed.
    internal void EndEdit(Guid roomId)
    {
        if (!this.IsEditOpen || roomId != _roomId)
        {
            return;
        }

        this.EditClosing?.Invoke();

        if (!string.Equals(this.EditDraft, _seed, StringComparison.Ordinal))
        {
            _endedEdits[_targetId] = this.EditDraft;
        }

        this.Cancel();
    }

    // The messages ended: a dialog on one goes, with what was typed for it.
    internal void EndOf(IReadOnlySet<Guid> ended)
    {
        if ((this.IsEditOpen || this.IsRecallOpen) && ended.Contains(_targetId))
        {
            this.EditClosing?.Invoke();
            this.Cancel();
            this.EditDraft = string.Empty;
        }

        foreach (Guid messageId in ended)
        {
            _ = _endedEdits.Remove(messageId);
        }
    }

    /// <summary>Opens the recall confirmation (never shows the message text).</summary>
    public void BeginRecall(Guid messageId)
    {
        this.Begin(messageId);
        this.IsRecallOpen = true;
    }

    /// <summary>Closes both dialogs without sending anything.</summary>
    [RelayCommand]
    private void Cancel()
    {
        this.IsEditOpen = false;
        this.IsRecallOpen = false;
        _targetId = Guid.Empty;
        this.Attempt.Clear();
    }

    /// <summary>Sends the edited text.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveEdit))]
    private async Task SaveEditAsync()
    {
        if (_roomId == Guid.Empty || _targetId == Guid.Empty || string.IsNullOrWhiteSpace(this.EditDraft))
        {
            return;
        }

        Guid roomId = _roomId;
        Guid targetId = _targetId;
        string body = this.EditDraft.Trim();
        _ = await this.AttemptAsync(roomId, () => _session.EditMessageAsync(roomId, targetId, body), static status => status).ConfigureAwait(true);
    }

    /// <summary>Confirms the recall.</summary>
    [RelayCommand]
    private async Task ConfirmRecallAsync()
    {
        if (_roomId == Guid.Empty || _targetId == Guid.Empty)
        {
            return;
        }

        // Captured before the await: the dialog may be replaced or the room switched while the request is pending.
        Guid roomId = _roomId;
        Guid targetId = _targetId;
        if (!_isChannelRoom(roomId))
        {
            _ = await this.AttemptAsync(roomId, () => _session.RecallMessageAsync(roomId, targetId), static status => status).ConfigureAwait(true);
            return;
        }

        int epoch = _noticeEpoch;
        (bool done, ChannelRecallResult? result) = await this
            .AttemptAsync(roomId, () => _channelSession.RecallChannelMessageAsync(roomId, targetId), static reply => reply.Status)
            .ConfigureAwait(true);
        if (done && result is not null)
        {
            // The command ends once the server replied; the confirmation is observed on its own so another recall can start at once.
            _ = this.ObserveConfirmationAsync(roomId, epoch, result.Confirmed);
        }
    }

    // Closes the dialog that asked when it was done, or shows the failure in it. A dialog opened since stays as it is.
    private async Task<(bool Done, T? Value)> AttemptAsync<T>(Guid roomId, Func<Task<T>> call, Func<T, OpStatus> statusOf)
    {
        this.Error = string.Empty;
        int turn = this.Attempt.Turn;
        (bool done, T? value) = await this.Attempt
            .RunAsync(
                async () =>
                {
                    try
                    {
                        return await call().ConfigureAwait(true);
                    }
                    finally
                    {
                        // Another room is open by now: the dialog of the old one goes, and a failure is told outside it.
                        if (turn == this.Attempt.Turn && _activeRoomId() != roomId)
                        {
                            this.Cancel();
                        }
                    }
                },
                statusOf,
                this.RefusalText)
            .ConfigureAwait(true);
        if (turn == this.Attempt.Turn)
        {
            if (done)
            {
                this.Cancel();
            }
            else
            {
                this.Error = this.Attempt.Text;
            }
        }

        return (done, value);
    }

    private string RefusalText(OpStatus status)
        => status switch
        {
            OpStatus.Forbidden or OpStatus.Unauthorized => _loc.OmnichannelErrorNoPermission,
            OpStatus.RateLimited => _loc.RateLimitedNotice,
            OpStatus.Ok or OpStatus.NotFound or OpStatus.Invalid or OpStatus.Conflict or OpStatus.Unavailable or OpStatus.Fault or OpStatus.Stale or _ => _loc.Get("MessageActionFailed"),
        };

    /// <summary>Shows the not-confirmed notice only while it is still about the latest recall dialog and the same room.</summary>
    private async Task ObserveConfirmationAsync(Guid roomId, int epoch, Task<bool> confirmed)
    {
        try
        {
            if (!await confirmed.ConfigureAwait(true) && epoch == _noticeEpoch && _activeRoomId() == roomId)
            {
                this.Notice = _loc.Get("ChannelRecallNotConfirmed");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A faulted confirmation wait shows no notice; the pushed recalled message is the source of truth.
        }
    }

    /// <summary>Dismisses the recall notice.</summary>
    [RelayCommand]
    private void DismissNotice()
    {
        _noticeEpoch++;
        this.Notice = string.Empty;
    }

    private void Begin(Guid messageId)
    {
        _noticeEpoch++;
        this.Notice = string.Empty;
        this.Error = string.Empty;
        this.Attempt.Clear();
        _roomId = _activeRoomId();
        _targetId = messageId;
    }
}
