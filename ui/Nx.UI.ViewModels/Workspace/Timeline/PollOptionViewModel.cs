// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>One option of a poll card.</summary>
public sealed class PollOptionViewModel : ObservableObject
{
    private readonly PollVoteState _vote;
    private readonly PollLabels _labels;
    private readonly bool _closed;
    private readonly bool _canVote;
    private readonly bool _tied;
    private readonly int _bit;

    internal PollOptionViewModel(
        int index,
        string text,
        int count,
        int voterCount,
        int viewerMask,
        bool multiple,
        bool closed,
        bool canVote,
        bool isTop,
        bool tied,
        PollLabels labels,
        PollVoteState vote,
        IAsyncRelayCommand voteCommand,
        bool canShowVoters,
        PollVoterList voters)
    {
        _vote = vote;
        _labels = labels;
        _closed = closed;
        _canVote = canVote;
        _tied = tied;
        _bit = 1 << index;
        this.Index = index;
        this.Voters = voters;
        this.Text = text;
        this.IsMultiple = multiple;
        this.IsMine = (viewerMask & _bit) != 0;
        this.IsTop = isTop;
        // A closed poll keeps the column of marks only where the member chose something.
        this.HasMarkColumn = !closed || viewerMask != 0;
        this.Share = voterCount == 0 ? 0 : 100.0 * count / voterCount;
        this.CountText = string.Format(labels.Culture, labels.OptionCountFormat, count);
        this.PercentText = voterCount == 0
            ? string.Empty
            : string.Format(labels.Culture, labels.PercentFormat, Math.Round(this.Share).ToString(CultureInfo.InvariantCulture));
        this.VoteCommand = voteCommand;
        this.CanShowVoters = canShowVoters;
        this.ShowVotersCommand = new AsyncRelayCommand(voters.ShowAsync);
        this.MoreVotersCommand = new AsyncRelayCommand(voters.ShowMoreAsync);
    }

    /// <summary>Position in the poll.</summary>
    public int Index { get; }

    /// <summary>Option text.</summary>
    public string Text { get; }

    /// <summary>Share of the voters who picked it, in percent.</summary>
    public double Share { get; }

    /// <summary>How many picked it.</summary>
    public string CountText { get; }

    /// <summary>The share in words; empty when nobody voted.</summary>
    public string PercentText { get; }

    /// <summary>Whether <see cref="PercentText"/> says anything.</summary>
    public bool HasPercent => this.PercentText.Length > 0;

    /// <summary>Whether more than one option may be picked.</summary>
    public bool IsMultiple { get; }

    /// <summary>Whether the server holds it as the member's choice.</summary>
    public bool IsMine { get; }

    /// <summary>Whether a closed poll ended with no option above this one.</summary>
    public bool IsTop { get; }

    /// <summary>Whether its share is drawn in the strong colour: an open poll, or a winner.</summary>
    public bool IsTopOrOpen => !_closed || this.IsTop;

    /// <summary>Whether it is shown as chosen: what is on its way, else what the server holds.</summary>
    public bool IsChosen => ((_vote.WantedMask ?? (this.IsMine ? _bit : 0)) & _bit) != 0;

    /// <summary>A choice the server has not confirmed.</summary>
    public bool IsSending => this.IsChosen && !this.IsMine;

    /// <summary>A choice the server holds.</summary>
    public bool HasCheck => this.IsChosen && this.IsMine;

    /// <summary>Whether the empty mark is drawn: only where a tap would vote.</summary>
    public bool ShowEmptyMark => _canVote && !this.IsChosen;

    /// <summary>Whether the row keeps room for a mark.</summary>
    public bool HasMarkColumn { get; }

    /// <summary>What a tap on a chosen option does, or <see langword="null"/>.</summary>
    public string? Hint => _canVote && this.IsChosen ? _labels.UnpickHint : null;

    /// <summary>What a screen reader says.</summary>
    public string AccessibleName
    {
        get
        {
            string name = this.IsChosen ? string.Format(_labels.Culture, _labels.SelectedOptionFormat, this.Text) : this.Text;
            if (this.IsSending)
            {
                name += ", " + _labels.Sending;
            }

            name += ", " + this.CountText;
            if (this.HasPercent)
            {
                name += ", " + this.PercentText;
            }

            return this.IsTop && _closed ? name + ", " + (_tied ? _labels.TiedSuffix : _labels.TopSuffix) : name;
        }
    }

    /// <summary>Picks or takes back this option.</summary>
    public IAsyncRelayCommand VoteCommand { get; }

    /// <summary>Whether the member may ask who voted for it.</summary>
    public bool CanShowVoters { get; }

    /// <summary>The names loaded, kept across the rows of this message.</summary>
    public PollVoterList Voters { get; }

    /// <summary>Loads the first names.</summary>
    public IAsyncRelayCommand ShowVotersCommand { get; }

    /// <summary>Loads the next names.</summary>
    public IAsyncRelayCommand MoreVotersCommand { get; }

    internal void Refresh()
    {
        this.OnPropertyChanged(nameof(this.IsChosen));
        this.OnPropertyChanged(nameof(this.IsSending));
        this.OnPropertyChanged(nameof(this.HasCheck));
        this.OnPropertyChanged(nameof(this.ShowEmptyMark));
        this.OnPropertyChanged(nameof(this.Hint));
        this.OnPropertyChanged(nameof(this.AccessibleName));
    }
}
