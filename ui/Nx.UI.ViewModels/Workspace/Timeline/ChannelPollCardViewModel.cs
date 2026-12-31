// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>One option of a platform poll as the card shows it.</summary>
/// <param name="Text">The option.</param>
/// <param name="CountText">How often it was chosen; empty while the results are hidden.</param>
/// <param name="Share">Its share of all choices, 0 to 100.</param>
/// <param name="IsChosen">Whether the organization's account chose it.</param>
/// <param name="OwnChoiceText">The words for that mark.</param>
/// <param name="AccessibleName">What a screen reader says for the row.</param>
public sealed record ChannelPollOptionRow(string Text, string CountText, double Share, bool IsChosen, string OwnChoiceText, string AccessibleName)
{
    /// <summary>Whether a count is shown.</summary>
    public bool HasCount => this.CountText.Length > 0;
}

/// <summary>
/// The card of a poll of a platform's group. It only shows what was last read, and one button asks for it again: nobody
/// votes here, and nobody is named.
/// </summary>
public sealed partial class ChannelPollCardViewModel : ObservableObject
{
    /// <summary>How many options show before the member asks for the rest.</summary>
    public const int ShownOptions = 10;

    private readonly ChannelPollItem _poll;
    private readonly ChannelPollLabels _labels;
    private readonly string _platform;
    private readonly ChannelPollReadState _state;
    private readonly ChannelPollOptionRow[] _all;

    /// <summary>Creates the card.</summary>
    /// <param name="poll">What was last read.</param>
    /// <param name="labels">The words.</param>
    /// <param name="platform">The platform's name.</param>
    /// <param name="isEnded">Whether the poll takes no more votes.</param>
    /// <param name="canRead">Whether the results can be asked for now.</param>
    /// <param name="state">What the member did with this poll.</param>
    /// <param name="read">Asks for the results.</param>
    public ChannelPollCardViewModel(
        ChannelPollItem poll,
        ChannelPollLabels labels,
        string platform,
        bool isEnded,
        bool canRead,
        ChannelPollReadState state,
        Func<Task> read)
    {
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(read);
        _poll = poll;
        _labels = labels;
        _platform = platform;
        _state = state;
        this.IsEnded = isEnded;
        this.CanRead = canRead;
        long sum = poll.Options.Sum(static o => (long)o.Votes);
        _all = [.. poll.Options.Select(o => this.Row(o, sum))];
        this.ReadCommand = new AsyncRelayCommand(read, () => !_state.IsReading);
    }

    /// <summary>What the member did with this poll.</summary>
    public ChannelPollReadState ReadState => _state;

    /// <summary>Asks for the results.</summary>
    public AsyncRelayCommand ReadCommand { get; }

    /// <summary>The line above the options.</summary>
    public string Title => this.Format(_labels.TitleFormat, _platform);

    /// <summary>The options shown.</summary>
    public IReadOnlyList<ChannelPollOptionRow> Options
        => _state.ShowsAll || _all.Length <= ShownOptions ? _all : _all[..ShownOptions];

    /// <summary>Whether options are left out until asked for.</summary>
    public bool CanShowMore => !_state.ShowsAll && _all.Length > ShownOptions;

    /// <summary>The words of the button that shows the rest.</summary>
    public string ShowMoreText => _labels.ShowMore;

    /// <summary>Whether no result was ever read.</summary>
    public bool IsNotRead => _all.Length == 0 && !_poll.ResultHidden;

    /// <summary>Said while nothing was read.</summary>
    public string NotReadText => _labels.NotRead;

    /// <summary>When the results were read; empty before the first read.</summary>
    public string UpdatedText => _poll.RefreshedAtUtc is { } at
        ? this.Format(_labels.UpdatedAtFormat, at.ToLocalTime().ToString("g", _labels.Culture))
        : string.Empty;

    /// <summary>Whether <see cref="UpdatedText"/> is shown.</summary>
    public bool HasUpdated => _poll.RefreshedAtUtc is not null;

    /// <summary>Whether the platform has something newer than what is shown.</summary>
    public bool IsOutdated => _poll.IsOutdated;

    /// <summary>Said then.</summary>
    public string OutdatedText => _labels.Outdated;

    /// <summary>Whether the platform hides the results.</summary>
    public bool IsResultHidden => _poll.ResultHidden;

    /// <summary>Said then.</summary>
    public string HiddenText => this.Format(_labels.HiddenFormat, _platform);

    /// <summary>Whether options past the kept ones exist.</summary>
    public bool IsCut => _poll.OptionsCut;

    /// <summary>Said then.</summary>
    public string CutText => _labels.Cut;

    /// <summary>Whether the poll takes no more votes.</summary>
    public bool IsEnded { get; }

    /// <summary>Said then.</summary>
    public string EndedText => _labels.Ended;

    /// <summary>Whether the button is there at all.</summary>
    public bool CanRead { get; }

    /// <summary>The words of the button.</summary>
    public string ReadText => _labels.Refresh;

    /// <summary>What the last press came to; empty when there is nothing to say.</summary>
    public string NoticeText => _state.NoticeVersion < _poll.Version
        ? string.Empty
        : _state.Notice switch
        {
            ChannelPollReadNotice.Failed => this.Format(_labels.FailedFormat, _platform),
            ChannelPollReadNotice.TooSoon => _labels.TooSoon,
            ChannelPollReadNotice.None => string.Empty,
            _ => string.Empty,
        };

    /// <summary>Whether <see cref="NoticeText"/> is shown.</summary>
    public bool HasNotice => this.NoticeText.Length > 0;

    /// <summary>Shows the rest of the options.</summary>
    [RelayCommand]
    private void ShowMore() => _state.ShowAll();

    /// <summary>Takes in what <see cref="ReadState"/> holds now.</summary>
    public void Refresh()
    {
        this.OnPropertyChanged(nameof(this.Options));
        this.OnPropertyChanged(nameof(this.CanShowMore));
        this.OnPropertyChanged(nameof(this.NoticeText));
        this.OnPropertyChanged(nameof(this.HasNotice));
        this.ReadCommand.NotifyCanExecuteChanged();
    }

    private ChannelPollOptionRow Row(ChannelPollOptionItem option, long sum)
    {
        string count = _poll.ResultHidden ? string.Empty : this.Format(_labels.CountFormat, option.Votes);
        double share = _poll.ResultHidden || sum <= 0 ? 0 : option.Votes * 100d / sum;
        IEnumerable<string> said = new[] { option.Text, count, option.Chosen ? _labels.OwnChoice : string.Empty }.Where(static s => s.Length > 0);
        return new ChannelPollOptionRow(option.Text, count, share, option.Chosen, _labels.OwnChoice, string.Join(", ", said));
    }

    private string Format(string format, object value) => string.Format(_labels.Culture, format, value);
}
