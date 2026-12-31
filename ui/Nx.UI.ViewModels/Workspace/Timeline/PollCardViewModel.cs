// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// The poll of a message row. Counts and bars are those of one state of the server and never move before its answer;
/// only the member's marks show what is on its way.
/// </summary>
public sealed class PollCardViewModel
{
    private readonly long _version;
    private readonly int _viewerMask;

    internal PollCardViewModel(
        PollItem poll,
        MessageRowRights rights,
        PollLabels labels,
        PollVoteState voteState,
        Func<int, Task<bool>> vote,
        Action close,
        Action showVoters,
        Func<int, Guid, Task<(IReadOnlyList<PollVoterItem> Voters, bool HasMore)?>> listVoters,
        Func<int, PollVoterList> voterList)
    {
        _version = poll.Version;
        _viewerMask = poll.ViewerMask ?? 0;
        voteState.Follow(_version, _viewerMask);
        this.VoteState = voteState;

        bool closed = rights.IsPollClosed;
        int most = poll.Counts.Count == 0 ? 0 : poll.Counts.Max();
        bool tie = most > 0 && poll.Counts.Count(c => c == most) > 1;
        PollOptionViewModel[] options = new PollOptionViewModel[poll.Options.Count];
        for (int i = 0; i < options.Length; i++)
        {
            int option = i;
            int bit = 1 << i;
            int count = i < poll.Counts.Count ? poll.Counts[i] : 0;
            PollVoterList voters = voterList(option);
            voters.Follow(poll.Version, !poll.Anonymous && rights.CanListVoters ? after => listVoters(option, after) : null);
            options[i] = new PollOptionViewModel(
                option,
                poll.Options[i],
                count,
                poll.VoterCount,
                _viewerMask,
                poll.Multiple,
                closed,
                rights.CanVote,
                closed && count > 0 && count == most,
                tie,
                labels,
                voteState,
                new AsyncRelayCommand(
                    () => voteState.ToggleAsync(bit, poll.Multiple, _viewerMask, _version, vote),
                    () => rights.CanVote,
                    AsyncRelayCommandOptions.AllowConcurrentExecutions),
                !poll.Anonymous && rights.CanListVoters && count > 0,
                voters);
        }

        this.Options = options;
        this.VoterCountText = poll.VoterCount == 0
            ? closed ? labels.NobodyVoted : labels.NobodyVotedYet
            : string.Format(labels.Culture, labels.VoterCountFormat, poll.VoterCount);
        this.CanOpenVoters = !poll.Anonymous && rights.CanListVoters && poll.VoterCount > 0;

        List<string> details = [];
        if (closed)
        {
            details.Add(labels.Closed);
        }
        else
        {
            details.Add(poll.Multiple ? labels.Multiple : labels.OneChoice);
        }

        if (poll.Anonymous)
        {
            details.Add(labels.Anonymous);
        }

        if (!closed && poll.ClosesAtUtc is { } end)
        {
            details.Add(string.Format(labels.Culture, labels.EndsAtFormat, end.ToLocalTime().ToString("g", labels.Culture)));
        }

        // The space before a dot does not break, so no line starts with one.
        this.DetailText = string.Join("\u00A0· ", details);
        this.CanClose = rights.CanClosePoll;
        this.CloseText = labels.End;
        this.CloseName = labels.Close;
        this.CloseCommand = new RelayCommand(close, () => rights.CanClosePoll);
        this.OpenVotersCommand = new RelayCommand(showVoters);
    }

    /// <summary>The options with their counts.</summary>
    public IReadOnlyList<PollOptionViewModel> Options { get; }

    /// <summary>What the member asked for and the server has not shown yet.</summary>
    public PollVoteState VoteState { get; }

    /// <summary>How many members voted.</summary>
    public string VoterCountText { get; }

    /// <summary>Whether the member may open the list of who voted.</summary>
    public bool CanOpenVoters { get; }

    /// <summary>Single or multiple choice, anonymous and the end time, or closed.</summary>
    public string DetailText { get; }

    /// <summary>Whether the member may close the poll.</summary>
    public bool CanClose { get; }

    /// <summary>Label of the close button.</summary>
    public string CloseText { get; }

    /// <summary>What a screen reader says for the close button.</summary>
    public string CloseName { get; }

    /// <summary>Asks whether to close the poll.</summary>
    public RelayCommand CloseCommand { get; }

    /// <summary>Opens the list of who voted.</summary>
    public RelayCommand OpenVotersCommand { get; }

    /// <summary>Shows the marks of what is asked for now.</summary>
    public void Refresh()
    {
        // Only a state that already shows the wish takes it away: an older row may still be on screen.
        this.VoteState.Follow(0, _viewerMask);
        for (int i = 0; i < this.Options.Count; i++)
        {
            this.Options[i].Refresh();
        }
    }
}
