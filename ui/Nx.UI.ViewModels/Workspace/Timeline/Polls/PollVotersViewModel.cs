// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.ViewModels.Workspace.Timeline.Polls;

/// <summary>One member in the list of who voted.</summary>
public sealed record PollVoterRow(string Name, string Initials, int ColorIndex, byte[]? Picture);

/// <summary>One option of the list of who voted: its header, and the members once it is opened.</summary>
public sealed partial class PollVoterSectionViewModel : ObservableObject
{
    private readonly PollLabels _labels;
    private readonly Func<Guid, byte[]?> _pictureOf;
    private PollVoterList? _list;
    private int _count;

    internal PollVoterSectionViewModel(string text, LocalizationService localization, PollLabels labels, Func<Guid, byte[]?> pictureOf)
    {
        this.L = localization;
        _labels = labels;
        _pictureOf = pictureOf;
        this.Text = text;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>Option text.</summary>
    public string Text { get; }

    /// <summary>Count and share.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderName))]
    public partial string ResultText { get; private set; } = string.Empty;

    /// <summary>What a screen reader says for the header.</summary>
    public string HeaderName => this.Text + ", " + this.ResultText;

    /// <summary>Whether the members are shown.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; private set; }

    /// <summary>The members loaded.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PollVoterRow> Rows { get; private set; } = [];

    /// <summary>Whether names are on their way.</summary>
    public bool IsLoading => _list?.IsLoading == true;

    /// <summary>Whether the last read failed.</summary>
    public bool HasFailed => _list?.HasFailed == true;

    /// <summary>Whether nobody chose this option.</summary>
    public bool IsEmpty => _count == 0 || (_list is { IsLoaded: true, IsLoading: false } && this.Rows.Count == 0);

    /// <summary>Whether more names follow.</summary>
    public bool HasMore => _list?.HasMoreVoters == true;

    // The counts and the names of the state on screen. The list is the one the message keeps.
    internal void Follow(PollVoterList list, int count, int voterCount)
    {
        if (!ReferenceEquals(_list, list))
        {
            this.Detach();
            _list = list;
            list.PropertyChanged += this.OnListChanged;
        }

        bool wasEmpty = _count == 0;
        _count = count;
        double share = voterCount == 0 ? 0 : 100.0 * count / voterCount;
        this.ResultText = string.Format(_labels.Culture, _labels.OptionCountFormat, count) + " · "
            + string.Format(_labels.Culture, _labels.PercentFormat, Math.Round(share).ToString(System.Globalization.CultureInfo.InvariantCulture));
        this.ShowRows();
        if (this.IsExpanded && wasEmpty && count > 0)
        {
            _ = list.OpenAsync();
        }
    }

    internal void Expand()
    {
        this.IsExpanded = true;
        if (_count > 0 && _list is { } list)
        {
            _ = list.OpenAsync();
        }

        this.ShowRows();
    }

    // The list is kept by the message and is no longer looked at.
    internal void Detach()
    {
        if (_list is { } list)
        {
            list.PropertyChanged -= this.OnListChanged;
            list.Pause();
        }
    }

    [RelayCommand]
    private void Toggle()
    {
        if (this.IsExpanded)
        {
            this.IsExpanded = false;
            _list?.Pause();
        }
        else
        {
            this.Expand();
        }
    }

    [RelayCommand]
    private void Retry() => _ = _list?.RetryAsync();

    [RelayCommand]
    private void More() => _ = _list?.ShowMoreAsync();

    private void OnListChanged(object? sender, PropertyChangedEventArgs e) => this.ShowRows();

    private void ShowRows()
    {
        this.Rows = _count == 0 || _list is null
            ? []
            : [.. _list.Items.Select(v => new PollVoterRow(
                v.DisplayName,
                VietnameseTextFolder.ExtractInitials(v.DisplayName),
                AvatarPalette.FromId(v.MemberId),
                _pictureOf(v.MemberId)))];
        this.OnPropertyChanged(nameof(this.IsLoading));
        this.OnPropertyChanged(nameof(this.HasFailed));
        this.OnPropertyChanged(nameof(this.IsEmpty));
        this.OnPropertyChanged(nameof(this.HasMore));
    }
}

/// <summary>The list of who voted in one poll, option by option.</summary>
public sealed partial class PollVotersViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly Func<Guid, byte[]?> _pictureOf;
    private Guid _messageId;
    private Guid _roomId;
    private long _roomSeq;

    internal PollVotersViewModel(LocalizationService localization, Func<Guid, byte[]?> pictureOf)
    {
        _loc = localization;
        _pictureOf = pictureOf;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True while the list is on screen.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>The question asked.</summary>
    [ObservableProperty]
    public partial string Question { get; private set; } = string.Empty;

    /// <summary>One per option.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PollVoterSectionViewModel> Sections { get; private set; } = [];

    internal void Show(ChatMessageItem message, PollCardViewModel card)
    {
        // Whatever offered it, nobody is shown who voted in an anonymous poll.
        if (message.Poll is not { Anonymous: false } poll)
        {
            return;
        }

        this.Close();
        _messageId = message.MessageId;
        _roomId = message.RoomId;
        _roomSeq = message.RoomSeq;
        this.Question = message.Body;
        PollLabels labels = PollLabels.Create(_loc);
        PollVoterSectionViewModel[] sections = [.. card.Options.Select(o => new PollVoterSectionViewModel(o.Text, _loc, labels, _pictureOf))];
        this.Sections = sections;
        this.Fill(poll, card);
        int most = 0;
        for (int i = 1; i < poll.Counts.Count && i < sections.Length; i++)
        {
            most = poll.Counts[i] > poll.Counts[most] ? i : most;
        }

        this.IsOpen = true;
        if (sections.Length > 0)
        {
            sections[most].Expand();
        }
    }

    // The rows of the open room after they changed: a recalled or gone message takes its list with it. A poll that
    // ended keeps its row, and who voted can still be read.
    internal void Follow(Guid roomId, IEnumerable<TimelineEntryViewModel> entries)
    {
        if (!this.IsOpen)
        {
            return;
        }

        MessageEntryViewModel? row = roomId == _roomId
            ? entries.OfType<MessageEntryViewModel>().FirstOrDefault(e => e.MessageId == _messageId)
            : null;
        if (row is { Poll: { } card, Message.Poll: { } poll })
        {
            this.Fill(poll, card);
        }
        else
        {
            this.Close();
        }
    }

    internal void CloseIfShowing(IReadOnlySet<Guid> ended)
    {
        if (this.IsOpen && ended.Contains(_messageId))
        {
            this.Close();
        }
    }

    internal void CloseIfHidden(Guid roomId, long upToSeq, IReadOnlySet<Guid> messageIds)
    {
        if (this.IsOpen && roomId == _roomId && (messageIds.Contains(_messageId) || (_roomSeq > 0 && _roomSeq <= upToSeq)))
        {
            this.Close();
        }
    }

    /// <summary>Hides the list and lets go of the names.</summary>
    [RelayCommand]
    internal void Close()
    {
        if (!this.IsOpen)
        {
            return;
        }

        this.IsOpen = false;
        for (int i = 0; i < this.Sections.Count; i++)
        {
            this.Sections[i].Detach();
        }

        this.Sections = [];
        this.Question = string.Empty;
    }

    private void Fill(PollItem poll, PollCardViewModel card)
    {
        for (int i = 0; i < this.Sections.Count && i < card.Options.Count; i++)
        {
            this.Sections[i].Follow(card.Options[i].Voters, i < poll.Counts.Count ? poll.Counts[i] : 0, poll.VoterCount);
        }
    }
}
