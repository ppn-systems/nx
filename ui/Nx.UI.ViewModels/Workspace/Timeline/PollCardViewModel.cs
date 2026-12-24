// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// The poll of a message row. It is built from one state and never changes what it shows by itself: a vote is shown
/// when the server's state arrives, so a refused one leaves the card as it was.
/// </summary>
public sealed class PollCardViewModel
{
    private bool _busy;

    internal PollCardViewModel(
        PollItem poll,
        MessageRowRights rights,
        PollLabels labels,
        Func<int, Task> vote,
        Func<Task> close,
        Func<int, Guid, Task<(IReadOnlyList<PollVoterItem> Voters, bool HasMore)?>> listVoters,
        Func<int, PollVoterList> voterList)
    {
        PollOptionViewModel[] options = new PollOptionViewModel[poll.Options.Count];
        int mine = poll.ViewerMask ?? 0;
        for (int i = 0; i < options.Length; i++)
        {
            int option = i;
            int bit = 1 << i;
            int count = i < poll.Counts.Count ? poll.Counts[i] : 0;
            int next = poll.Multiple ? mine ^ bit : (mine & bit) != 0 ? 0 : bit;
            PollVoterList voters = voterList(option);
            voters.Follow(poll.Version, !poll.Anonymous && rights.CanListVoters ? after => listVoters(option, after) : null);
            options[i] = new PollOptionViewModel(
                poll.Options[i],
                count,
                poll.VoterCount,
                (mine & bit) != 0,
                labels,
                new AsyncRelayCommand(() => this.RunAsync(() => vote(next)), () => rights.CanVote && !_busy),
                !poll.Anonymous && rights.CanListVoters && count > 0,
                voters);
        }

        this.Options = options;
        this.VoterCountText = string.Format(labels.Culture, labels.VoterCountFormat, poll.VoterCount);
        List<string> details = [];
        if (poll.Anonymous)
        {
            details.Add(labels.Anonymous);
        }

        if (poll.Multiple)
        {
            details.Add(labels.Multiple);
        }

        if (rights.IsPollClosed)
        {
            details.Add(labels.Closed);
        }
        else if (poll.ClosesAtUtc is { } end)
        {
            details.Add(string.Format(labels.Culture, labels.EndsAtFormat, end.ToLocalTime().ToString("g", labels.Culture)));
        }

        this.DetailText = string.Join(" · ", details);
        this.CanClose = rights.CanClosePoll;
        this.CloseText = labels.Close;
        this.CloseCommand = new AsyncRelayCommand(() => this.RunAsync(close), () => rights.CanClosePoll && !_busy);
    }

    /// <summary>The options with their counts.</summary>
    public IReadOnlyList<PollOptionViewModel> Options { get; }

    /// <summary>How many members voted.</summary>
    public string VoterCountText { get; }

    /// <summary>Anonymous, multiple choice, end time or closed.</summary>
    public string DetailText { get; }

    /// <summary>Whether <see cref="DetailText"/> says anything.</summary>
    public bool HasDetail => this.DetailText.Length > 0;

    /// <summary>Whether the member may close the poll.</summary>
    public bool CanClose { get; }

    /// <summary>Label of the close button.</summary>
    public string CloseText { get; }

    /// <summary>Closes the poll.</summary>
    public AsyncRelayCommand CloseCommand { get; }

    // One change at a time: each choice is computed from the state on screen.
    private async Task RunAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        this.RaiseCanExecute();
        try
        {
            await action().ConfigureAwait(true);
        }
        finally
        {
            _busy = false;
            this.RaiseCanExecute();
        }
    }

    private void RaiseCanExecute()
    {
        for (int i = 0; i < this.Options.Count; i++)
        {
            this.Options[i].VoteCommand.NotifyCanExecuteChanged();
        }

        this.CloseCommand.NotifyCanExecuteChanged();
    }
}
