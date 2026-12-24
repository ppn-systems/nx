// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>One option of a poll card.</summary>
public sealed class PollOptionViewModel
{
    internal PollOptionViewModel(
        string text,
        int count,
        int voterCount,
        bool isMine,
        PollLabels labels,
        IAsyncRelayCommand voteCommand,
        bool canShowVoters,
        PollVoterList voters)
    {
        this.Voters = voters;
        this.Text = text;
        this.IsMine = isMine;
        this.Share = voterCount == 0 ? 0 : 100.0 * count / voterCount;
        this.ResultText = string.Format(labels.Culture, labels.OptionResultFormat, count, Math.Round(this.Share).ToString(CultureInfo.InvariantCulture));
        this.AccessibleName = (isMine ? string.Format(labels.Culture, labels.SelectedOptionFormat, text) : text) + ", " + this.ResultText;
        this.VoteCommand = voteCommand;
        this.CanShowVoters = canShowVoters;
        this.ShowVotersText = labels.ShowVoters;
        this.MoreVotersText = labels.MoreVoters;
        this.ShowVotersCommand = new AsyncRelayCommand(voters.ShowAsync);
        this.MoreVotersCommand = new AsyncRelayCommand(voters.ShowMoreAsync);
    }

    /// <summary>Option text.</summary>
    public string Text { get; }

    /// <summary>Share of the voters who picked it, in percent.</summary>
    public double Share { get; }

    /// <summary>Count and share.</summary>
    public string ResultText { get; }

    /// <summary>What a screen reader says.</summary>
    public string AccessibleName { get; }

    /// <summary>Whether the member picked it.</summary>
    public bool IsMine { get; }

    /// <summary>Picks or takes back this option.</summary>
    public IAsyncRelayCommand VoteCommand { get; }

    /// <summary>Whether the member may ask who voted.</summary>
    public bool CanShowVoters { get; }

    /// <summary>Label of the button that asks who voted.</summary>
    public string ShowVotersText { get; }

    /// <summary>Label of the button that asks for more names.</summary>
    public string MoreVotersText { get; }

    /// <summary>The names loaded, kept across the rows of this message.</summary>
    public PollVoterList Voters { get; }

    /// <summary>Loads the first names.</summary>
    public IAsyncRelayCommand ShowVotersCommand { get; }

    /// <summary>Loads the next names.</summary>
    public IAsyncRelayCommand MoreVotersCommand { get; }
}
