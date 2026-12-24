// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>One option of a poll card.</summary>
public sealed partial class PollOptionViewModel : ObservableObject
{
    private readonly Func<Guid, Task<(IReadOnlyList<PollVoterItem> Voters, bool HasMore)?>> _listVoters;
    private readonly List<PollVoterItem> _voters = [];

    internal PollOptionViewModel(
        string text,
        int count,
        int voterCount,
        bool isMine,
        PollLabels labels,
        IAsyncRelayCommand voteCommand,
        bool canShowVoters,
        Func<Guid, Task<(IReadOnlyList<PollVoterItem> Voters, bool HasMore)?>> listVoters)
    {
        _listVoters = listVoters;
        this.Text = text;
        this.IsMine = isMine;
        this.Share = voterCount == 0 ? 0 : 100.0 * count / voterCount;
        this.ResultText = string.Format(labels.Culture, labels.OptionResultFormat, count, Math.Round(this.Share).ToString(CultureInfo.InvariantCulture));
        this.AccessibleName = (isMine ? string.Format(labels.Culture, labels.SelectedOptionFormat, text) : text) + ", " + this.ResultText;
        this.VoteCommand = voteCommand;
        this.CanShowVoters = canShowVoters;
        this.ShowVotersText = labels.ShowVoters;
        this.MoreVotersText = labels.MoreVoters;
        this.ShowVotersCommand = new AsyncRelayCommand(() => this.LoadVotersAsync(fromStart: true));
        this.MoreVotersCommand = new AsyncRelayCommand(() => this.LoadVotersAsync(fromStart: false));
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

    /// <summary>Loads the first names.</summary>
    public IAsyncRelayCommand ShowVotersCommand { get; }

    /// <summary>Loads the next names.</summary>
    public IAsyncRelayCommand MoreVotersCommand { get; }

    /// <summary>The names loaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVoters))]
    public partial string VotersText { get; set; } = string.Empty;

    /// <summary>Whether more names follow.</summary>
    [ObservableProperty]
    public partial bool HasMoreVoters { get; set; }

    /// <summary>Whether names are shown.</summary>
    public bool HasVoters => this.VotersText.Length > 0;

    private async Task LoadVotersAsync(bool fromStart)
    {
        Guid after = fromStart || _voters.Count == 0 ? Guid.Empty : _voters[^1].MemberId;
        if (await _listVoters(after).ConfigureAwait(true) is not { } page)
        {
            return;
        }

        if (fromStart)
        {
            _voters.Clear();
        }

        _voters.AddRange(page.Voters);
        this.VotersText = string.Join(", ", _voters.Select(static v => v.DisplayName));
        this.HasMoreVoters = page.HasMore;
    }
}
