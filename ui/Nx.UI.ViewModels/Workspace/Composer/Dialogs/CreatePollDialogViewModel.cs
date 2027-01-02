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
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;

namespace Nx.UI.ViewModels.Workspace.Composer.Dialogs;

/// <summary>
/// ViewModel for the Create Poll dialog launched from the composer <c>...</c> menu. It stays open until the server
/// accepted the poll, so nothing typed is lost and nothing is queued.
/// </summary>
public sealed partial class CreatePollDialogViewModel : ObservableObject
{
    // Indexed by SelectedEndIndex.
    private static readonly TimeSpan?[] s_endsIn = [null, TimeSpan.FromHours(1), TimeSpan.FromDays(1), TimeSpan.FromDays(7)];
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<Func<Guid, NewPoll, Task<OpStatus>>> _bindSubmit;
    private Func<Guid, NewPoll, Task<OpStatus>>? _submit;

    // One per opening, so a retry after an unanswered request cannot make a second poll.
    private Guid _clientMessageId;

    // Set while the form is for a poll of a platform's group.
    private Func<NewChannelPoll, Task<ChannelPollActResult>>? _channelSubmit;
    private Action<string>? _tell;
    private string _platform = string.Empty;

    // What was sent under that id. An edited form is another poll, so it is sent under a new one.
    private string? _sentContent;

    /// <summary>Initializes a new <see cref="CreatePollDialogViewModel"/>.</summary>
    public CreatePollDialogViewModel(
        LocalizationService localization,
        TimeProvider time,
        Func<Func<Guid, NewPoll, Task<OpStatus>>> bindSubmit)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(bindSubmit);
        _loc = localization;
        _time = time;
        _bindSubmit = bindSubmit;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Editable poll answer choices.</summary>
    public ObservableRangeList<PollOptionInputViewModel> Options { get; } = [];

    /// <summary>The end times offered, in the active language.</summary>
    public IReadOnlyList<string> EndChoices { get; private set; } = [];

    /// <summary>True when the Create Poll dialog is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Poll question text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    public partial string Question { get; set; } = string.Empty;

    /// <summary>Whether more than one option may be picked.</summary>
    [ObservableProperty]
    public partial bool IsMultiple { get; set; }

    /// <summary>Whether nobody can see who voted.</summary>
    [ObservableProperty]
    public partial bool IsAnonymous { get; set; }

    /// <summary>Position in <see cref="EndChoices"/>.</summary>
    [ObservableProperty]
    public partial int SelectedEndIndex { get; set; }

    /// <summary>Why the poll was not created.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorText { get; set; } = string.Empty;

    /// <summary>Whether <see cref="ErrorText"/> says anything.</summary>
    public bool HasError => this.ErrorText.Length > 0;

    /// <summary>True when fewer than <see cref="ComposerLimits.MaxPollOptions"/> options exist.</summary>
    public bool CanAddOption => this.Options.Count < ComposerLimits.MaxPollOptions;

    /// <summary>Whether the poll goes to a platform's group, which has no end time.</summary>
    public bool IsChannel => _channelSubmit is not null;

    /// <summary>Said above the button of such a poll; empty for an internal one.</summary>
    public string ChannelNoticeText => this.IsChannel ? _loc.Format(nameof(LocalizationService.ChannelPollCreateNotice), _platform) : string.Empty;

    /// <summary>True when a question and at least 2 non-empty, different options are filled.</summary>
    public bool CanCreate
    {
        get
        {
            List<string> options = this.FilledOptions();
            return !string.IsNullOrWhiteSpace(this.Question)
                && options.Count >= 2
                && options.Distinct(StringComparer.OrdinalIgnoreCase).Count() == options.Count;
        }
    }

    /// <summary>True when two filled options say the same, which keeps the poll from being created.</summary>
    public bool HasAlikeOptions
    {
        get
        {
            List<string> options = this.FilledOptions();
            return options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count;
        }
    }

    /// <summary>Opens the poll dialog with 2 blank choices.</summary>
    public void Open()
    {
        _channelSubmit = null;
        _tell = null;
        this.Reset();
        _submit = _bindSubmit();
        this.IsOpen = true;
    }

    /// <summary>Opens the form for a poll of a platform's group.</summary>
    /// <param name="submit">Sends it to the conversation the form was opened in.</param>
    /// <param name="platform">The platform's name.</param>
    /// <param name="tell">Shows an outcome once the form is gone.</param>
    internal void OpenForChannel(Func<NewChannelPoll, Task<ChannelPollActResult>> submit, string platform, Action<string> tell)
    {
        _channelSubmit = submit;
        _tell = tell;
        _platform = platform;
        _submit = null;
        this.Reset();
        this.IsOpen = true;
    }

    private void Reset()
    {
        this.OnPropertyChanged(nameof(this.IsChannel));
        this.OnPropertyChanged(nameof(this.ChannelNoticeText));
        this.Question = string.Empty;
        this.Options.ReplaceAll(
        [
            new PollOptionInputViewModel(_loc.Format(nameof(LocalizationService.PollOptionPlaceholderFormat), 1), false, this.NotifyValidity, this.RemoveOption),
            new PollOptionInputViewModel(_loc.Format(nameof(LocalizationService.PollOptionPlaceholderFormat), 2), false, this.NotifyValidity, this.RemoveOption),
        ]);
        this.EndChoices = [_loc.PollEndNever, _loc.PollEndInHour, _loc.PollEndInDay, _loc.PollEndInWeek];
        this.OnPropertyChanged(nameof(this.EndChoices));
        this.SelectedEndIndex = 0;
        this.IsMultiple = false;
        this.IsAnonymous = false;
        this.ErrorText = string.Empty;
        this.OnPropertyChanged(nameof(this.CanAddOption));
        this.NotifyValidity();
        _clientMessageId = Guid.CreateVersion7();
        _sentContent = null;
    }

    [RelayCommand]
    private void Close() => this.IsOpen = false;

    [RelayCommand]
    private void AddOption()
    {
        if (this.Options.Count >= ComposerLimits.MaxPollOptions)
        {
            return;
        }

        int nextNumber = this.Options.Count + 1;
        this.Options.Add(new PollOptionInputViewModel(
            _loc.Format(nameof(LocalizationService.PollOptionPlaceholderFormat), nextNumber),
            canRemove: true,
            this.NotifyValidity,
            this.RemoveOption));
        this.UpdateRemoveFlags();
        this.OnPropertyChanged(nameof(this.CanAddOption));
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmCreateAsync()
    {
        if (this.CanCreate && _channelSubmit is { } send)
        {
            await this.SendChannelPollAsync(send).ConfigureAwait(true);
            return;
        }

        if (!this.CanCreate || _submit is not { } submit)
        {
            return;
        }

        // A line break cannot be typed into a question or an option, so it keeps the parts apart.
        string content = string.Join('\n', [this.Question.Trim(), .. this.FilledOptions(), $"{this.IsMultiple} {this.IsAnonymous} {this.SelectedEndIndex}"]);
        if (_sentContent is not null && !string.Equals(_sentContent, content, StringComparison.Ordinal))
        {
            _clientMessageId = Guid.CreateVersion7();
        }

        _sentContent = content;
        Guid clientMessageId = _clientMessageId;
        this.ErrorText = string.Empty;
        TimeSpan? endsIn = s_endsIn[Math.Clamp(this.SelectedEndIndex, 0, s_endsIn.Length - 1)];
        OpStatus status = await submit(
            clientMessageId,
            new NewPoll(this.Question.Trim(), this.FilledOptions(), this.IsMultiple, this.IsAnonymous, _time.GetUtcNow() + endsIn))
            .ConfigureAwait(true);

        // The answer of an earlier opening says nothing about the form on screen.
        if (clientMessageId != _clientMessageId)
        {
            return;
        }

        if (status == OpStatus.Ok)
        {
            this.IsOpen = false;
        }
        else
        {
            this.ErrorText = _loc.PollCreateFailed;
        }
    }

    // Sent once. Done and unknown close the form, so that a second press cannot make a second poll by accident.
    private async Task SendChannelPollAsync(Func<NewChannelPoll, Task<ChannelPollActResult>> send)
    {
        Guid opening = _clientMessageId;
        Action<string>? tell = _tell;
        string platform = _platform;
        this.ErrorText = string.Empty;
        ChannelPollActResult result = await send(new NewChannelPoll(this.Question.Trim(), this.FilledOptions(), this.IsMultiple, this.IsAnonymous))
            .ConfigureAwait(true);
        bool shown = this.IsOpen && opening == _clientMessageId;
        if (result is ChannelPollActResult.Done or ChannelPollActResult.Unknown)
        {
            if (shown)
            {
                this.IsOpen = false;
            }

            tell?.Invoke(result == ChannelPollActResult.Done ? _loc.ChannelPollCreateDone : _loc.ChannelPollCreateUnknown);
        }
        else if (shown)
        {
            this.ErrorText = ChannelPollActText.Of(_loc, result, platform);
        }
        else
        {
            tell?.Invoke(ChannelPollActText.Of(_loc, result, platform));
        }
    }

    private List<string> FilledOptions()
        => [.. this.Options.Select(static o => (o.Text ?? string.Empty).Trim()).Where(static t => t.Length > 0)];

    private void RemoveOption(PollOptionInputViewModel option)
    {
        if (this.Options.Count <= 2)
        {
            return;
        }

        _ = this.Options.Remove(option);
        this.UpdateRemoveFlags();
        this.OnPropertyChanged(nameof(this.CanAddOption));
        this.NotifyValidity();
    }

    private void UpdateRemoveFlags()
    {
        bool allowRemove = this.Options.Count > 2;
        for (int i = 0; i < this.Options.Count; i++)
        {
            this.Options[i].CanRemove = allowRemove;
        }
    }

    private void NotifyValidity()
    {
        this.OnPropertyChanged(nameof(this.CanCreate));
        this.OnPropertyChanged(nameof(this.HasAlikeOptions));
    }
}
