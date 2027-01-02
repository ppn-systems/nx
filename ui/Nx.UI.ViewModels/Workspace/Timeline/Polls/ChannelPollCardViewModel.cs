// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.Timeline.Polls;

/// <summary>One option of a platform poll as the card shows it.</summary>
/// <param name="Text">The option.</param>
/// <param name="CountText">How often it was chosen; empty while the results are hidden.</param>
/// <param name="Share">Its share of all choices, 0 to 100.</param>
/// <param name="IsChosen">Whether the organization's account chose it.</param>
/// <param name="OwnChoiceText">The words for that mark.</param>
/// <param name="AccessibleName">What a screen reader says for the row.</param>
/// <param name="IsMarked">Whether the member marked it for the next vote.</param>
/// <param name="Toggle">Marks or unmarks it; <see langword="null"/> where nobody can vote.</param>
public sealed record ChannelPollOptionRow(string Text, string CountText, double Share, bool IsChosen, string OwnChoiceText, string AccessibleName, bool IsMarked = false, IRelayCommand? Toggle = null)
{
    /// <summary>Whether the option can be marked.</summary>
    public bool CanMark => this.Toggle is not null;

    /// <summary>Whether a count is shown.</summary>
    public bool HasCount => this.CountText.Length > 0;
}

/// <summary>
/// The card of a poll of a platform's group. It shows what was last read. A tap marks an option on this device only, one
/// button sends the whole choice as the organization's account, and nothing is sent by itself. No voter of the platform
/// is named.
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
    private readonly ChannelPollCardActions? _acts;

    /// <summary>Creates the card.</summary>
    /// <param name="poll">What was last read.</param>
    /// <param name="labels">The words.</param>
    /// <param name="platform">The platform's name.</param>
    /// <param name="isEnded">Whether the poll takes no more votes.</param>
    /// <param name="canRead">Whether the results can be asked for now.</param>
    /// <param name="state">What the member did with this poll.</param>
    /// <param name="read">Asks for the results.</param>
    /// <param name="acts">Voting and ending; <see langword="null"/> for a card that only shows.</param>
    public ChannelPollCardViewModel(
        ChannelPollItem poll,
        ChannelPollLabels labels,
        string platform,
        bool isEnded,
        bool canRead,
        ChannelPollReadState state,
        Func<Task> read,
        ChannelPollCardActions? acts = null)
    {
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(read);
        _poll = poll;
        _labels = labels;
        _platform = platform;
        _state = state;
        _acts = acts;
        acts?.State.Follow(poll.Version);
        this.IsEnded = isEnded;
        this.CanRead = canRead;
        long sum = poll.Options.Sum(static o => (long)o.Votes);
        _all = [.. poll.Options.Select(o => this.Row(o, sum))];
        this.ReadCommand = new AsyncRelayCommand(read, () => !_state.IsReading);
        this.SendCommand = new AsyncRelayCommand(this.SendAsync, () => this.HasUnsentChoice && acts?.State.IsBusy == false);
        this.EndCommand = new RelayCommand(() => acts?.End(), () => acts?.State.IsBusy == false);
        this.ToggleAddOptionCommand = new RelayCommand(() =>
        {
            this.IsAddingOption = !this.IsAddingOption;
            if (!this.IsAddingOption)
            {
                this.NewOptionText = string.Empty;
            }
        });
        this.ConfirmAddOptionCommand = new AsyncRelayCommand(this.AddOptionAsync, () => !string.IsNullOrWhiteSpace(this.NewOptionText));
        this.SharePollCommand = new AsyncRelayCommand(this.ShareAsync, () => acts?.Share is not null);
    }

    /// <summary>Opens or closes the inline add-option input.</summary>
    public RelayCommand ToggleAddOptionCommand { get; }

    /// <summary>Submits the new poll option.</summary>
    public AsyncRelayCommand ConfirmAddOptionCommand { get; }

    /// <summary>Shares the poll to the group.</summary>
    public AsyncRelayCommand SharePollCommand { get; }

    /// <summary>Whether adding new options is offered.</summary>
    public bool CanExtend => _acts?.AddOption is not null && !this.IsEnded;

    /// <summary>Whether the inline add-option row is open.</summary>
    [ObservableProperty]
    public partial bool IsAddingOption { get; set; }

    /// <summary>Draft text for a new poll option.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmAddOptionCommand))]
    public partial string NewOptionText { get; set; } = string.Empty;

    /// <summary>Localized add-option link text.</summary>
    public string AddOptionText => _labels.AddOption;

    /// <summary>Localized add-option placeholder.</summary>
    public string AddOptionPlaceholder => _labels.AddOptionPlaceholder;

    /// <summary>Whether sharing the poll is offered.</summary>
    public bool CanSharePoll => _acts?.Share is not null;

    /// <summary>Localized share-poll link text.</summary>
    public string SharePollText => _labels.Share;

    private async Task AddOptionAsync()
    {
        if (_acts?.AddOption is null || string.IsNullOrWhiteSpace(this.NewOptionText))
        {
            return;
        }

        string text = this.NewOptionText.Trim();
        this.NewOptionText = string.Empty;
        this.IsAddingOption = false;
        await _acts.AddOption(text).ConfigureAwait(true);
    }

    private Task ShareAsync() => _acts?.Share?.Invoke() ?? Task.CompletedTask;

    /// <summary>What the member marked and asked for; <see langword="null"/> where nothing can be asked.</summary>
    public ChannelPollActState? ActState => _acts?.State;

    /// <summary>Sends the whole choice.</summary>
    public AsyncRelayCommand SendCommand { get; }

    /// <summary>Asks before the poll is ended.</summary>
    public RelayCommand EndCommand { get; }

    private bool CanVoteNow => _acts is { CanVote: true } && !this.IsEnded && !_poll.OptionsCut && _all.Length > 0;

    // Whether the marks differ from what the account chose.
    private bool HasUnsentChoice => this.CanVoteNow && _acts!.State.Marked is { } marked && !marked.SetEquals(this.Chosen());

    /// <summary>Whether the send button is there.</summary>
    public bool ShowsSend => this.HasUnsentChoice;

    /// <summary>The words of that button.</summary>
    public string SendText => _acts?.State.Marked is { Count: 0 } ? _labels.TakeBack : _labels.Send;

    /// <summary>Under whose name a vote goes; empty where nobody can vote.</summary>
    public string VoteNoteText => this.CanVoteNow ? this.Format(_labels.VoteAsFormat, _platform) : string.Empty;

    /// <summary>Whether <see cref="VoteNoteText"/> is shown.</summary>
    public bool HasVoteNote => this.CanVoteNow;

    /// <summary>Whether a request is on its way.</summary>
    public bool IsSending => _acts?.State.IsBusy == true;

    /// <summary>Said then.</summary>
    public string SendingText => this.Format(_labels.PendingFormat, _platform);

    /// <summary>Said of a poll with more options than a vote can be made for.</summary>
    public string TooManyText => _labels.TooManyOptions;

    /// <summary>Whether <see cref="TooManyText"/> is shown.</summary>
    public bool HasTooMany => _acts is { CanVote: true } && !this.IsEnded && _poll.OptionsCut;

    /// <summary>Who last voted from Nx.</summary>
    public string VotedText => _acts?.VotedText ?? string.Empty;

    /// <summary>Whether <see cref="VotedText"/> is shown.</summary>
    public bool HasVoted => this.VotedText.Length > 0;

    /// <summary>Who created the poll from Nx.</summary>
    public string CreatedText => _acts?.CreatedText ?? string.Empty;

    /// <summary>Whether <see cref="CreatedText"/> is shown.</summary>
    public bool HasCreated => this.CreatedText.Length > 0;

    /// <summary>How the last request came out; empty when there is nothing to say.</summary>
    public string ActNoticeText => _acts?.State is not { Result: { } result } state || state.ResultVersion < _poll.Version
        ? string.Empty
        : result switch
        {
            ChannelPollActResult.Changed => _labels.Changed,
            ChannelPollActResult.Busy => _labels.Busy,
            ChannelPollActResult.Limited => _labels.Limit,
            ChannelPollActResult.Refused => this.Format(_labels.RefusedFormat, _platform),
            ChannelPollActResult.Unknown => this.Format(_labels.UnknownFormat, _platform),
            ChannelPollActResult.NotSent => this.Format(_labels.NotSentFormat, _platform),
            ChannelPollActResult.Done => string.Empty,
            _ => string.Empty,
        };

    /// <summary>Whether <see cref="ActNoticeText"/> is shown.</summary>
    public bool HasActNotice => this.ActNoticeText.Length > 0;

    /// <summary>Whether the end button is there.</summary>
    public bool ShowsEnd => _acts is { CanEnd: true } && !this.IsEnded;

    /// <summary>Its words.</summary>
    public string EndText => _labels.End;

    /// <summary>What the member did with this poll.</summary>
    public ChannelPollReadState ReadState => _state;

    /// <summary>Asks for the results.</summary>
    public AsyncRelayCommand ReadCommand { get; }

    /// <summary>The line above the options.</summary>
    public string Title => this.Format(_labels.TitleFormat, _platform);

    /// <summary>The options shown.</summary>
    public IReadOnlyList<ChannelPollOptionRow> Options
        => [.. (_state.ShowsAll || _all.Length <= ShownOptions ? _all : _all[..ShownOptions]).Select(this.Marked)];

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
        this.OnPropertyChanged(nameof(this.ShowsSend));
        this.OnPropertyChanged(nameof(this.SendText));
        this.OnPropertyChanged(nameof(this.IsSending));
        this.OnPropertyChanged(nameof(this.ActNoticeText));
        this.OnPropertyChanged(nameof(this.HasActNotice));
        this.SendCommand.NotifyCanExecuteChanged();
        this.EndCommand.NotifyCanExecuteChanged();
    }

    private IEnumerable<int> Chosen() => Enumerable.Range(0, _poll.Options.Count).Where(i => _poll.Options[i].Chosen);

    // The row with the member's mark and the command that changes it.
    private ChannelPollOptionRow Marked(ChannelPollOptionRow row, int position)
    {
        if (!this.CanVoteNow)
        {
            return row;
        }

        ChannelPollActState state = _acts!.State;
        bool marked = state.Marked?.Contains(position) ?? row.IsChosen;
        return row with
        {
            IsMarked = marked,
            AccessibleName = marked ? $"{row.AccessibleName}, {_labels.Marked}" : row.AccessibleName,
            Toggle = new RelayCommand(() => state.Toggle(position, this.Chosen(), _poll.Multiple, _poll.Version), () => !state.IsBusy),
        };
    }

    private Task SendAsync()
        => this.HasUnsentChoice ? _acts!.Vote(_acts.State.Choice) : Task.CompletedTask;

    private ChannelPollOptionRow Row(ChannelPollOptionItem option, long sum)
    {
        string count = _poll.ResultHidden ? string.Empty : this.Format(_labels.CountFormat, option.Votes);
        double share = _poll.ResultHidden || sum <= 0 ? 0 : option.Votes * 100d / sum;
        IEnumerable<string> said = new[] { option.Text, count, option.Chosen ? _labels.OwnChoice : string.Empty }.Where(static s => s.Length > 0);
        return new ChannelPollOptionRow(option.Text, count, share, option.Chosen, _labels.OwnChoice, string.Join(", ", said));
    }

    private string Format(string format, object value) => string.Format(_labels.Culture, format, value);
}
