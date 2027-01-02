// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>The second choice of a clear: its label, what it does in words, and the request.</summary>
internal sealed record EveryoneClear(string Choice, string Message, Func<Task<OpStatus>> Send);

/// <summary>
/// The one question asked before a history is cleared or a group is left or dissolved. It holds the conversation it was
/// opened for, so the answer goes there whatever is on screen by then. Nothing is sent before <see cref="ConfirmCommand"/>.
/// </summary>
public sealed partial class DangerConfirmViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private Func<Task<OpStatus>>? _send;
    private Func<Task>? _done;
    private Func<OpStatus, string?>? _refusalText;
    private EveryoneClear? _everyone;
    private string _onlyMeMessage = string.Empty;
    private Guid _roomId;

    // Set while the question is about a poll.
    private Guid _pollMessageId;

    // Changes with every close: an answer to an earlier question leaves the one asked now alone.
    private int _turn;

    internal DangerConfirmViewModel(LocalizationService localization)
    {
        _loc = localization;
        this.Notice = new ActionNotice(localization);
    }

    /// <summary>Why it was not done. A failure that arrives after the question was closed is raised as late.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True while the question is on screen.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial bool IsOpen { get; set; }

    /// <summary>What is about to be done.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>The conversation by name and what happens to it.</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    /// <summary>What else the member should know, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    public partial string Warning { get; set; } = string.Empty;

    /// <summary>True when <see cref="Warning"/> has something to show.</summary>
    public bool HasWarning => !string.IsNullOrEmpty(this.Warning);

    /// <summary>The label of the button that does it.</summary>
    [ObservableProperty]
    public partial string ConfirmText { get; set; } = string.Empty;

    /// <summary>True when the member also has to tick that they understand.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial bool NeedsAcknowledgement { get; set; }

    /// <summary>The tick.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial bool IsAcknowledged { get; set; }

    /// <summary>True while the request is on its way.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>True when the member may also clear for the others, and chooses which.</summary>
    [ObservableProperty]
    public partial bool OffersEveryone { get; set; }

    /// <summary>The second choice is picked: the others lose the history too.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OnlyForMe))]
    public partial bool ForEveryone { get; set; }

    /// <summary>The first choice, picked whenever the question is opened.</summary>
    public bool OnlyForMe
    {
        get => !this.ForEveryone;
        set
        {
            if (value)
            {
                this.ForEveryone = false;
            }
        }
    }

    /// <summary>The label of the second choice.</summary>
    [ObservableProperty]
    public partial string EveryoneChoiceText { get; set; } = string.Empty;

    /// <summary>
    /// Asks before <paramref name="room"/>'s history is cleared: for this member, or, when <paramref name="everyone"/> is
    /// given and chosen, for every member.
    /// </summary>
    internal void AskClear(ConversationRoomItem room, Func<Task<OpStatus>> send, Func<Task> done, EveryoneClear? everyone)
        => this.Ask(
            room,
            _loc.DangerClearTitle,
            _loc.Format(nameof(LocalizationService.DangerClearMessageFormat), room.Title),
            string.Empty,
            _loc.DangerClearConfirmButton,
            needsAcknowledgement: false,
            send,
            done,
            refusalText: null,
            everyone);

    /// <summary>
    /// Asks before the member leaves <paramref name="room"/>. The server refuses a leave the client offered only for a
    /// unit's room it did not know as one.
    /// </summary>
    internal void AskLeave(ConversationRoomItem room, bool leavesNoLeader, Func<Task<OpStatus>> send, Func<Task> done)
        => this.Ask(
            room,
            _loc.DangerLeaveTitle,
            _loc.Format(nameof(LocalizationService.DangerLeaveMessageFormat), room.Title),
            leavesNoLeader ? _loc.DangerLeaveNoLeaderWarning : string.Empty,
            _loc.LeaveGroupButtonLabel,
            needsAcknowledgement: false,
            send,
            done,
            status => status == OpStatus.Forbidden ? _loc.DangerLeaveRefusedNotice : null);

    /// <summary>Asks before <paramref name="room"/> is dissolved for everybody.</summary>
    internal void AskDissolve(ConversationRoomItem room, Func<Task<OpStatus>> send, Func<Task> done)
        => this.Ask(
            room,
            _loc.DangerDissolveTitle,
            _loc.Format(nameof(LocalizationService.DangerDissolveMessageFormat), room.Title),
            string.Empty,
            _loc.DeleteGroupButtonLabel,
            needsAcknowledgement: true,
            send,
            done,
            refusalText: null);

    /// <summary>Asks before a poll of <paramref name="room"/> is ended for everybody.</summary>
    internal void AskClosePoll(ConversationRoomItem room, Guid messageId, Func<Task<OpStatus>> send)
    {
        if (this.IsOpen)
        {
            return;
        }

        this.Ask(
            room,
            _loc.PollEndQuestionTitle,
            _loc.PollEndQuestionMessage,
            string.Empty,
            _loc.PollEndButton,
            needsAcknowledgement: false,
            send,
            static () => Task.CompletedTask,
            refusalText: null);
        _pollMessageId = messageId;
    }

    /// <summary>
    /// Asks before a poll of a platform's group is ended. The question closes at once on "yes": the card says what came
    /// of it, which can take minutes.
    /// </summary>
    internal void AskEndChannelPoll(ConversationRoomItem room, Func<Task> end)
        => this.Ask(
            room,
            _loc.ChannelPollEnd,
            _loc.ChannelPollEndQuestion,
            string.Empty,
            _loc.ChannelPollEnd,
            needsAcknowledgement: false,
            () =>
            {
                _ = end();
                return Task.FromResult(OpStatus.Ok);
            },
            static () => Task.CompletedTask,
            refusalText: null);

    /// <summary>Closes the question about a poll that is no longer among those that may be ended.</summary>
    internal void CloseIfPollGone(IReadOnlyCollection<Guid> open)
    {
        if (this.IsOpen && _pollMessageId != Guid.Empty && !open.Contains(_pollMessageId))
        {
            this.Close();
        }
    }

    /// <summary>Closes the question when <paramref name="roomId"/> is the conversation it is about.</summary>
    internal void CloseIfAbout(Guid roomId)
    {
        if (this.IsOpen && _roomId == roomId)
        {
            this.Close();
        }
    }

    /// <summary>Closes the question, and tells nothing about a request on its way: the session is over.</summary>
    internal void Abandon()
    {
        this.Notice.Forget();
        this.Close();
    }

    private void Ask(
        ConversationRoomItem room,
        string title,
        string message,
        string warning,
        string confirmText,
        bool needsAcknowledgement,
        Func<Task<OpStatus>> send,
        Func<Task> done,
        Func<OpStatus, string?>? refusalText,
        EveryoneClear? everyone = null)
    {
        // A second press of the button that asked changes nothing.
        if (this.IsOpen)
        {
            return;
        }

        _roomId = room.RoomId;
        _pollMessageId = Guid.Empty;
        _send = send;
        _done = done;
        _refusalText = refusalText;
        this.Notice.Clear();
        // No choice is held while the last one is put back.
        _everyone = null;
        this.ForEveryone = false;
        _everyone = everyone;
        _onlyMeMessage = message;
        this.OffersEveryone = everyone is not null;
        this.EveryoneChoiceText = everyone?.Choice ?? string.Empty;
        this.Title = title;
        this.Message = message;
        this.Warning = warning;
        this.ConfirmText = confirmText;
        this.NeedsAcknowledgement = needsAcknowledgement;
        this.IsAcknowledged = false;
        this.IsBusy = false;
        this.IsOpen = true;
    }

    // The second choice says what the others lose and needs the tick; a tick given for one choice does not stand for the other.
    partial void OnForEveryoneChanged(bool value)
    {
        if (_everyone is not { } everyone)
        {
            return;
        }

        this.Message = value ? everyone.Message : _onlyMeMessage;
        this.NeedsAcknowledgement = value;
        this.IsAcknowledged = false;
        this.Notice.Clear();
    }

    private bool CanConfirm() => this.IsOpen && !this.IsBusy && (!this.NeedsAcknowledgement || this.IsAcknowledged);

    // Concurrent: a request whose question was closed does not hold up the next one. CanConfirm stops a second click.
    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanConfirm))]
    private async Task ConfirmAsync()
    {
        if (!this.CanConfirm() || _send is not { } onlyMe || _done is not { } done)
        {
            return;
        }

        Func<Task<OpStatus>> send = this.ForEveryone && _everyone is { } everyone ? everyone.Send : onlyMe;

        int asked = _turn;
        this.IsBusy = true;
        bool did = await this.Notice.RunAsync(send, _refusalText).ConfigureAwait(true);
        if (asked == _turn)
        {
            this.IsBusy = false;
        }

        if (!did)
        {
            return;
        }

        if (asked == _turn)
        {
            this.Close();
        }

        await done().ConfigureAwait(true);
    }

    [RelayCommand]
    private void Close()
    {
        if (!this.IsOpen)
        {
            return;
        }

        _turn++;
        _send = null;
        _done = null;
        _refusalText = null;
        _everyone = null;
        this.IsOpen = false;
        this.IsBusy = false;
        this.Notice.Clear();
    }
}
