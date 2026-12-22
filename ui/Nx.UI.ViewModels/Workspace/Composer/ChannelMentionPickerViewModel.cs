// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// Participant picker opened by typing <c>@</c> in the composer of an omnichannel group conversation. It never writes
/// the composer text itself: acceptance returns the new text and caret. Names live in memory only, are dropped on
/// conversation switch, and are never logged or stored.
/// </summary>
public sealed partial class ChannelMentionPickerViewModel : ObservableObject, IDisposable
{
    private const int MaxVisible = 8;
    private const int MaxQueryLength = 30;

    private readonly IGroupParticipantClient? _client;
    private readonly LocalizationService _loc;
    private readonly Func<ConversationRoomItem?> _activeRoom;
    private readonly Func<bool> _composerAllowsMentions;
    private readonly List<Entry> _entries = [];
    private Guid _conversationId;
    private bool _loaded;
    private bool _truncated;
    private int _total;
    private CancellationTokenSource? _cts;
    private string _lastText = string.Empty;
    private int _lastCaret;
    private int _dismissedAt = -1;
    private string? _dismissedPrefix;

    /// <summary>Creates the picker; a <see langword="null"/> <paramref name="client"/> keeps it unavailable.</summary>
    public ChannelMentionPickerViewModel(
        IGroupParticipantClient? client,
        LocalizationService localization,
        Func<ConversationRoomItem?> activeRoom,
        Func<bool> composerAllowsMentions)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(activeRoom);
        ArgumentNullException.ThrowIfNull(composerAllowsMentions);
        _client = client;
        _loc = localization;
        _activeRoom = activeRoom;
        _composerAllowsMentions = composerAllowsMentions;
    }

    /// <summary>Rows currently offered (at most eight).</summary>
    public ObservableRangeList<ChannelMentionCandidateViewModel> Candidates { get; } = [];

    /// <summary>True while the picker is shown.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True while the participant list is loading.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>True when the last load failed.</summary>
    [ObservableProperty]
    public partial bool HasError { get; set; }

    /// <summary>True when the picker is open, loaded and nobody matches.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>True when the loaded list does not cover every member of the group.</summary>
    [ObservableProperty]
    public partial bool IsPartial { get; set; }

    /// <summary>True when the draft already holds the most mentions one message may carry.</summary>
    [ObservableProperty]
    public partial bool LimitReached { get; set; }

    /// <summary>Index of the highlighted row, or -1 when none.</summary>
    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    /// <summary>Index of the <c>@</c> that opened the picker.</summary>
    public int AtIndex { get; private set; }

    /// <summary>Text typed after the <c>@</c>.</summary>
    public string Query { get; private set; } = string.Empty;

    /// <summary>Set by the view while an input-method composition is active: the picker neither opens, filters nor accepts.</summary>
    public bool IsComposing { get; set; }

    /// <summary>Localized accessible name.</summary>
    public string AccessibleName => _loc.ChannelMentionPickerAccessibleName;

    /// <summary>Localized no-match text.</summary>
    public string NoMatchText => _loc.ChannelMentionNoMatch;

    /// <summary>Localized loading text.</summary>
    public string LoadingText => _loc.ChannelMentionLoading;

    /// <summary>Localized load-failure text.</summary>
    public string ErrorText => _loc.ChannelMentionLoadFailed;

    /// <summary>Localized partial-list hint.</summary>
    public string PartialHint => _loc.GroupParticipantsPartialHint;

    /// <summary>Localized mention-limit text.</summary>
    public string LimitText => _loc.Format("ChannelMentionLimitFormat", ComposerLimits.MaxChannelMentions);

    /// <summary>Selects the conversation; cancels the running load and drops the previous names when it changed.</summary>
    public void SetConversation(Guid conversationId)
    {
        if (conversationId == _conversationId)
        {
            return;
        }

        this.CancelAndClear();
        _conversationId = conversationId;
    }

    /// <summary>Re-evaluates the trigger for the current composer text and caret.</summary>
    public void Update(string text, int caret, ComposerMentionDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (this.IsComposing)
        {
            return;
        }

        text ??= string.Empty;
        caret = Math.Clamp(caret, 0, text.Length);
        _lastText = text;
        _lastCaret = caret;

        if (!this.IsAvailable())
        {
            this.CloseQuietly();
            return;
        }

        int at = FindTrigger(text, caret, draft);
        if (at < 0)
        {
            this.CloseQuietly();
            return;
        }

        if (this.IsDismissed(text, caret, at))
        {
            this.CloseQuietly();
            return;
        }

        _dismissedAt = -1;
        _dismissedPrefix = null;
        if (draft.Count >= ComposerLimits.MaxChannelMentions)
        {
            this.IsOpen = false;
            this.LimitReached = true;
            return;
        }

        this.LimitReached = false;
        bool opening = !this.IsOpen;
        this.AtIndex = at;
        this.Query = text.Substring(at + 1, caret - at - 1);
        this.IsOpen = true;
        if ((opening || !this.HasError) && !_loaded && _cts is null)
        {
            _ = this.LoadAsync();
        }

        this.ApplyFilter();
    }

    /// <summary>Moves the highlight down, wrapping at the end.</summary>
    public void MoveNext()
    {
        int count = this.Candidates.Count;
        if (count > 0)
        {
            this.SelectedIndex = (this.SelectedIndex + 1) % count;
        }
    }

    /// <summary>Moves the highlight up, wrapping at the start.</summary>
    public void MovePrevious()
    {
        int count = this.Candidates.Count;
        if (count > 0)
        {
            this.SelectedIndex = this.SelectedIndex <= 0 ? count - 1 : this.SelectedIndex - 1;
        }
    }

    /// <summary>Dismisses the picker; the same <c>@</c> does not reopen until the text before the caret changes.</summary>
    public void Close()
    {
        if (this.IsOpen)
        {
            _dismissedAt = this.AtIndex;
            _dismissedPrefix = _lastText[..Math.Min(_lastCaret, _lastText.Length)];
        }

        this.CloseQuietly();
    }

    /// <summary>Accepts the highlighted row. Returns <see langword="false"/> with everything unchanged when it cannot.</summary>
    public bool TryAccept(string text, ComposerMentionDraft draft, out string newText, out int newCaret)
        => this.TryAcceptAt(this.SelectedIndex, text, draft, out newText, out newCaret);

    /// <summary>Accepts the row at <paramref name="index"/> (a click). Returns <see langword="false"/> when it cannot.</summary>
    public bool TryAcceptAt(int index, string text, ComposerMentionDraft draft, out string newText, out int newCaret)
    {
        ArgumentNullException.ThrowIfNull(draft);
        newText = text ?? string.Empty;
        newCaret = _lastCaret;
        if (this.IsComposing || !this.IsOpen || index < 0 || index >= this.Candidates.Count)
        {
            return false;
        }

        ChannelMentionCandidateViewModel row = this.Candidates[index];
        int caret = Math.Clamp(_lastCaret, 0, newText.Length);
        if (!draft.TryPick(newText, this.AtIndex, caret, row.ProviderUserId, row.DisplayName, out string picked, out int pickedCaret))
        {
            return false;
        }

        newText = picked;
        newCaret = pickedCaret;
        this.CloseQuietly();
        return true;
    }

    /// <summary>Raises the localized text properties after a language change.</summary>
    public void RefreshLocalizedText()
    {
        this.OnPropertyChanged(nameof(this.AccessibleName));
        this.OnPropertyChanged(nameof(this.NoMatchText));
        this.OnPropertyChanged(nameof(this.LoadingText));
        this.OnPropertyChanged(nameof(this.ErrorText));
        this.OnPropertyChanged(nameof(this.PartialHint));
        this.OnPropertyChanged(nameof(this.LimitText));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        this.CancelAndClear();
    }

    private static int FindTrigger(string text, int caret, ComposerMentionDraft draft)
    {
        int lowest = Math.Max(0, caret - MaxQueryLength - 1);
        for (int i = caret - 1; i >= lowest; i--)
        {
            char c = text[i];
            if (c == '\n')
            {
                return -1;
            }

            if (c == '@' && (i == 0 || char.IsWhiteSpace(text[i - 1])) && !draft.Covers(i))
            {
                return i;
            }
        }

        return -1;
    }

    private bool IsAvailable()
    {
        if (_client is null || _conversationId == Guid.Empty || !_composerAllowsMentions())
        {
            return false;
        }

        ConversationRoomItem? room = _activeRoom();
        return room is not null && ChannelMentionPolicy.Offers(room);
    }

    private bool IsDismissed(string text, int caret, int at)
        => at == _dismissedAt
            && _dismissedPrefix is not null
            && string.Equals(_dismissedPrefix, text[..caret], StringComparison.Ordinal);

    private void CloseQuietly()
    {
        this.IsOpen = false;
        this.LimitReached = false;
        this.IsEmpty = false;
        this.SelectedIndex = -1;
        this.Candidates.Clear();
    }

    private async Task LoadAsync()
    {
        IGroupParticipantClient? client = _client;
        if (client is null)
        {
            return;
        }

        Guid conversationId = _conversationId;
        CancellationTokenSource cts = new();
        _cts = cts;
        this.HasError = false;
        this.IsLoading = true;
        try
        {
            GroupParticipantList list = await client.GetAsync(conversationId, cts.Token).ConfigureAwait(true);
            if (!ReferenceEquals(_cts, cts) || cts.IsCancellationRequested || conversationId != _conversationId)
            {
                return;
            }

            if (list.Status != OpStatus.Ok)
            {
                this.HasError = true;
                return;
            }

            _entries.Clear();
            foreach (GroupParticipantItem item in list.Items)
            {
                _entries.Add(new Entry(item, VietnameseTextFolder.Fold(item.DisplayName)));
            }

            _loaded = true;
            _truncated = list.Truncated;
            _total = Math.Max(list.GroupMemberCount, 0);
            this.IsPartial = _truncated || _total > _entries.Count;
        }
        catch (OperationCanceledException)
        {
            // Cancelled by a conversation switch; nothing to show.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (ReferenceEquals(_cts, cts) && !cts.IsCancellationRequested)
            {
                this.HasError = true;
            }
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
                this.IsLoading = false;
                if (this.IsOpen)
                {
                    this.ApplyFilter();
                }
            }

            cts.Dispose();
        }
    }

    private void ApplyFilter()
    {
        if (!this.IsOpen)
        {
            return;
        }

        string query = VietnameseTextFolder.Fold(this.Query).Trim();
        List<(Entry Entry, int Rank)> hits = [];
        foreach (Entry entry in _entries)
        {
            int rank;
            if (query.Length == 0 || entry.Folded.StartsWith(query, StringComparison.Ordinal))
            {
                rank = 0;
            }
            else if ((" " + entry.Folded).Contains(" " + query, StringComparison.Ordinal))
            {
                rank = 1;
            }
            else
            {
                continue;
            }

            hits.Add((entry, rank));
        }

        hits.Sort(static (a, b) =>
        {
            int byRank = a.Rank.CompareTo(b.Rank);
            if (byRank != 0)
            {
                return byRank;
            }

            int byRecent = b.Entry.Item.LastMessageAt.CompareTo(a.Entry.Item.LastMessageAt);
            return byRecent != 0 ? byRecent : string.CompareOrdinal(a.Entry.Folded, b.Entry.Folded);
        });

        List<ChannelMentionCandidateViewModel> rows = new(Math.Min(hits.Count, MaxVisible));
        for (int i = 0; i < hits.Count && i < MaxVisible; i++)
        {
            rows.Add(new ChannelMentionCandidateViewModel(hits[i].Entry.Item));
        }

        this.Candidates.ReplaceAll(rows);
        this.IsEmpty = _loaded && rows.Count == 0;
        this.SelectedIndex = rows.Count == 0 ? -1 : Math.Clamp(this.SelectedIndex, 0, rows.Count - 1);
    }

    private void CancelAndClear()
    {
        CancellationTokenSource? cts = _cts;
        _cts = null;
        cts?.Cancel();
        _entries.Clear();
        _loaded = false;
        _truncated = false;
        _total = 0;
        _dismissedAt = -1;
        _dismissedPrefix = null;
        this.IsLoading = false;
        this.HasError = false;
        this.IsPartial = false;
        this.CloseQuietly();
    }

    private readonly record struct Entry(GroupParticipantItem Item, string Folded);
}
