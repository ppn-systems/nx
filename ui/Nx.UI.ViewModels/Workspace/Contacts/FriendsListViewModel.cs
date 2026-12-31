// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text.Search;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>
/// Friends tab projection of the Contacts workspace: Vietnamese-folded search with debounce,
/// label filter, A-Z sort, alphabet grouping and virtualized rows.
/// </summary>
public sealed partial class FriendsListViewModel : ObservableObject
{
    /// <summary>Debounce window applied to non-empty Friends search queries.</summary>
    public static readonly TimeSpan FriendsSearchDebounce = TimeSpan.FromMilliseconds(150);

    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly ContactLabelLookup _labels;
    private readonly ContactAvatarSource _avatars;
    private readonly Func<Guid, Task> _onOpenDirectChat;
    private readonly Func<Guid, Task> _onOpenMemberProfile;
    private readonly Func<Guid, Task> _onRemoveFriend;

    private readonly List<FriendContactItem> _allFriends = [];
    private readonly HashSet<Guid> _friendIdSet = [];
    private readonly Dictionary<Guid, FriendKeys> _friendKeys = [];
    private readonly Dictionary<Guid, FriendRow> _friendRows = [];
    private readonly Dictionary<string, ContactAlphaHeaderRowViewModel> _headerRows = new(StringComparer.Ordinal);
    private CancellationTokenSource? _friendsSearchCts;
    private int _refreshEpoch;

    private readonly record struct FriendKeys(string Name, string Email, string Letter);

    private sealed class FriendRow(FriendContactItem source, FriendContactItemViewModel item, int requestedEpoch)
    {
        public FriendContactItem Source { get; } = source;

        public FriendContactItemViewModel Item { get; } = item;

        public int RequestedEpoch { get; set; } = requestedEpoch;
    }

    internal FriendsListViewModel(
        LocalizationService localization,
        TimeProvider time,
        ContactLabelLookup labels,
        ContactAvatarSource avatars,
        Func<Guid, Task> onOpenDirectChat,
        Func<Guid, Task> onOpenMemberProfile,
        Func<Guid, Task> onRemoveFriend)
    {
        _loc = localization;
        _time = time;
        _labels = labels;
        _avatars = avatars;
        _onOpenDirectChat = onOpenDirectChat;
        _onOpenMemberProfile = onOpenMemberProfile;
        _onRemoveFriend = onRemoveFriend;
    }

    /// <summary>Raised when the View should scroll the mobile Contacts list to a specific alphabet group.</summary>
    public event Action<ContactAlphaGroupViewModel>? ScrollToAlphaGroupRequested;

    /// <summary>Alphabetical friend groups.</summary>
    public ObservableRangeList<ContactAlphaGroupViewModel> FriendGroups { get; } = [];

    /// <summary>Flat virtualized rows: an alphabet header row, then that letter's friend rows, repeated.</summary>
    public ObservableRangeList<ContactListRowViewModel> FriendRows { get; } = [];

    /// <summary>
    /// Completes when the last scheduled Friends search rebuild has run or been superseded (test hook).
    /// </summary>
    public Task FriendsSearchSettled { get; private set; } = Task.CompletedTask;

    /// <summary>Quick-jump alphabet letters present in <see cref="FriendGroups"/> for mobile Contacts.</summary>
    public ObservableRangeList<string> AlphabetIndexLetters { get; } = [];

    /// <summary>Search query in Friends list.</summary>
    [ObservableProperty]
    public partial string FriendsSearchQuery { get; set; } = string.Empty;

    /// <summary>When true, sorts friends Z-A instead of A-Z.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FriendsSortLabel))]
    public partial bool IsFriendsSortDescending { get; set; }

    /// <summary>Selected label filter for Friends list, or <see langword="null"/> for All.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FriendsFilterLabel))]
    public partial Guid? SelectedFriendsLabelFilterId { get; set; }

    /// <summary>Total accepted friends count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FriendsHeaderText))]
    public partial int TotalFriendsCount { get; set; }

    /// <summary>True when there are no matching friends.</summary>
    public bool HasNoFilteredFriends => this.FriendGroups.Count == 0;

    /// <summary>From about this many friends on, the letters at the edge of a phone are worth their room.</summary>
    public const int AlphabetIndexFriends = 30;

    /// <summary>True when the member has no friend at all.</summary>
    public bool HasNoFriends => this.TotalFriendsCount == 0;

    /// <summary>True when there are friends and the search or the label filter matches none.</summary>
    public bool IsNothingFound => this.TotalFriendsCount > 0 && this.HasNoFilteredFriends;

    /// <summary>True when the list is long enough for the letter index.</summary>
    public bool ShowsAlphabetIndex => this.FriendRows.Count - this.FriendGroups.Count >= AlphabetIndexFriends;

    /// <summary>Localized friends section header with count.</summary>
    public string FriendsHeaderText => _loc.Format("ContactsFriendsCountFormat", this.TotalFriendsCount);

    /// <summary>Localized active friends sort button label.</summary>
    public string FriendsSortLabel => this.IsFriendsSortDescending ? _loc.ContactsSortNameDesc : _loc.ContactsSortNameAsc;

    /// <summary>Localized active friends filter button label.</summary>
    public string FriendsFilterLabel => _labels.ResolveFilterLabel(this.SelectedFriendsLabelFilterId);

    /// <summary>Returns <see langword="true"/> when <paramref name="memberId"/> is an accepted friend.</summary>
    public bool IsFriend(Guid memberId)
        => memberId != Guid.Empty && _friendIdSet.Contains(memberId);

    /// <summary>Replaces the accepted friends with <paramref name="friends"/> without rebuilding the projection.</summary>
    internal void Apply(IReadOnlyList<FriendContactItem> friends)
    {
        _allFriends.Clear();
        _allFriends.AddRange(friends);

        _friendIdSet.Clear();
        _friendKeys.Clear();
        for (int i = 0; i < _allFriends.Count; i++)
        {
            FriendContactItem friend = _allFriends[i];
            _ = _friendIdSet.Add(friend.MemberId);
            string name = VietnameseTextFolder.Fold(friend.DisplayName);
            _friendKeys[friend.MemberId] = new FriendKeys(name, VietnameseTextFolder.Fold(friend.Email), ExtractSortLetter(name));
        }

        List<Guid>? stale = null;
        foreach (Guid id in _friendRows.Keys)
        {
            if (!_friendIdSet.Contains(id))
            {
                (stale ??= []).Add(id);
            }
        }

        if (stale is not null)
        {
            for (int i = 0; i < stale.Count; i++)
            {
                _ = _friendRows.Remove(stale[i]);
            }
        }

        _refreshEpoch++;
        this.TotalFriendsCount = _allFriends.Count;
    }

    /// <summary>Rebuilds the projection and re-raises its localized labels.</summary>
    internal void Rebuild()
    {
        this.CancelFriendsSearchDebounce();
        this.RebuildFriendGroups();

        this.OnPropertyChanged(nameof(this.FriendsHeaderText));
        this.OnPropertyChanged(nameof(this.FriendsSortLabel));
        this.OnPropertyChanged(nameof(this.FriendsFilterLabel));
    }

    partial void OnFriendsSearchQueryChanged(string value)
    {
        this.CancelFriendsSearchDebounce();
        if (string.IsNullOrWhiteSpace(value))
        {
            this.RebuildFriendGroups();
            this.FriendsSearchSettled = Task.CompletedTask;
            return;
        }

        CancellationTokenSource cts = new();
        _friendsSearchCts = cts;
        this.FriendsSearchSettled = this.RunFriendsSearchAsync(cts.Token);
    }

    private async Task RunFriendsSearchAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(FriendsSearchDebounce, _time, ct).ConfigureAwait(true);
            if (!ct.IsCancellationRequested)
            {
                this.RebuildFriendGroups();
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer query or an immediate rebuild.
        }
    }

    private void CancelFriendsSearchDebounce()
    {
        CancellationTokenSource? cts = _friendsSearchCts;
        if (cts is null)
        {
            return;
        }

        _friendsSearchCts = null;
        cts.Cancel();
        cts.Dispose();
    }

    [RelayCommand]
    private void ToggleFriendsSort()
    {
        this.CancelFriendsSearchDebounce();
        this.IsFriendsSortDescending = !this.IsFriendsSortDescending;
        this.RebuildFriendGroups();
    }

    [RelayCommand]
    private void SelectFriendsLabelFilter(Guid? labelId)
    {
        this.CancelFriendsSearchDebounce();
        this.SelectedFriendsLabelFilterId = labelId;
        this.RebuildFriendGroups();
    }

    /// <summary>Jumps to the contact group starting with <paramref name="letter"/> on mobile Contacts.</summary>
    [RelayCommand]
    private void JumpToAlphaLetter(string? letter)
    {
        if (string.IsNullOrEmpty(letter))
        {
            return;
        }

        for (int i = 0; i < this.FriendGroups.Count; i++)
        {
            if (string.Equals(this.FriendGroups[i].Letter, letter, StringComparison.Ordinal))
            {
                this.ScrollToAlphaGroupRequested?.Invoke(this.FriendGroups[i]);
                break;
            }
        }
    }

    private void RebuildFriendGroups()
    {
        HashSet<Guid>? labelPeerIds = _labels.ResolveFriendIdsForLabel(this.SelectedFriendsLabelFilterId);
        bool needleBlank = string.IsNullOrWhiteSpace(this.FriendsSearchQuery);
        string needle = needleBlank ? string.Empty : VietnameseTextFolder.Fold(this.FriendsSearchQuery);
        List<(FriendContactItem Friend, FriendKeys Keys)> filtered = new(_allFriends.Count);
        for (int i = 0; i < _allFriends.Count; i++)
        {
            FriendContactItem f = _allFriends[i];
            if (labelPeerIds is not null && !labelPeerIds.Contains(f.MemberId))
            {
                continue;
            }

            FriendKeys keys = _friendKeys[f.MemberId];
            if (!needleBlank
                && !(!string.IsNullOrWhiteSpace(f.DisplayName) && keys.Name.Contains(needle, StringComparison.Ordinal))
                && !(!string.IsNullOrWhiteSpace(f.Email) && keys.Email.Contains(needle, StringComparison.Ordinal)))
            {
                continue;
            }

            filtered.Add((f, keys));
        }

        bool descending = this.IsFriendsSortDescending;
        filtered.Sort((a, b) =>
        {
            int cmp = string.Compare(a.Keys.Name, b.Keys.Name, StringComparison.OrdinalIgnoreCase);
            return cmp == 0
                ? a.Friend.MemberId.CompareTo(b.Friend.MemberId)
                : (descending ? -cmp : cmp);
        });

        List<ContactAlphaGroupViewModel> groups = [];
        List<ContactListRowViewModel> rows = new(filtered.Count + 8);
        List<string> letters = [];
        string? currentLetter = null;
        List<FriendContactItemViewModel>? currentBucket = null;

        for (int i = 0; i < filtered.Count; i++)
        {
            string letter = filtered[i].Keys.Letter;
            if (!string.Equals(letter, currentLetter, StringComparison.Ordinal))
            {
                if (currentLetter is not null && currentBucket is not null)
                {
                    groups.Add(new ContactAlphaGroupViewModel(currentLetter, currentBucket));
                }

                currentLetter = letter;
                currentBucket = [];
                letters.Add(letter);
                rows.Add(this.GetHeaderRow(letter));
            }

            FriendContactItemViewModel friendItem = this.GetOrCreateFriendItem(filtered[i].Friend);
            currentBucket!.Add(friendItem);
            rows.Add(friendItem);
        }

        if (currentLetter is not null && currentBucket is not null)
        {
            groups.Add(new ContactAlphaGroupViewModel(currentLetter, currentBucket));
        }

        if (!RowsEqual(rows, this.FriendRows))
        {
            this.FriendRows.ReplaceAll(rows);
        }

        if (!GroupsEqual(groups, this.FriendGroups))
        {
            this.FriendGroups.ReplaceAll(groups);
        }

        if (!letters.SequenceEqual(this.AlphabetIndexLetters, StringComparer.Ordinal))
        {
            this.AlphabetIndexLetters.ReplaceAll(letters);
        }

        this.OnPropertyChanged(nameof(this.HasNoFilteredFriends));
        this.OnPropertyChanged(nameof(this.HasNoFriends));
        this.OnPropertyChanged(nameof(this.IsNothingFound));
        this.OnPropertyChanged(nameof(this.ShowsAlphabetIndex));
    }

    private ContactAlphaHeaderRowViewModel GetHeaderRow(string letter)
    {
        if (!_headerRows.TryGetValue(letter, out ContactAlphaHeaderRowViewModel? header))
        {
            header = new ContactAlphaHeaderRowViewModel(letter);
            _headerRows[letter] = header;
        }

        return header;
    }

    private FriendContactItemViewModel GetOrCreateFriendItem(FriendContactItem f)
    {
        if (_friendRows.TryGetValue(f.MemberId, out FriendRow? row)
            && string.Equals(row.Source.DisplayName, f.DisplayName, StringComparison.Ordinal)
            && string.Equals(row.Source.Email, f.Email, StringComparison.Ordinal)
            && row.Source.AvatarColorIndex == f.AvatarColorIndex
            && row.Source.AvatarObjectId == f.AvatarObjectId)
        {
            FriendContactItemViewModel existing = row.Item;
            if (existing.AvatarBytes is null)
            {
                byte[]? cached = f.AvatarBytes ?? _avatars.TryGetCached(f.AvatarObjectId);
                if (cached is not null)
                {
                    existing.AvatarBytes = cached;
                }
                else if (row.RequestedEpoch != _refreshEpoch)
                {
                    row.RequestedEpoch = _refreshEpoch;
                    _avatars.RequestInto(f.AvatarObjectId, b => existing.AvatarBytes = b);
                }
            }

            return existing;
        }

        FriendContactItemViewModel created = new(
            f.MemberId,
            f.DisplayName,
            f.Email,
            f.AvatarColorIndex,
            f.AvatarBytes ?? _avatars.TryGetCached(f.AvatarObjectId),
            _loc,
            _onOpenDirectChat,
            _onOpenMemberProfile,
            _onRemoveFriend);
        _friendRows[f.MemberId] = new FriendRow(f, created, _refreshEpoch);
        if (created.AvatarBytes is null)
        {
            _avatars.RequestInto(f.AvatarObjectId, b => created.AvatarBytes = b);
        }

        return created;
    }

    private static bool RowsEqual(List<ContactListRowViewModel> next, ObservableRangeList<ContactListRowViewModel> current)
    {
        if (next.Count != current.Count)
        {
            return false;
        }

        for (int i = 0; i < next.Count; i++)
        {
            if (!ReferenceEquals(next[i], current[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool GroupsEqual(List<ContactAlphaGroupViewModel> next, ObservableRangeList<ContactAlphaGroupViewModel> current)
    {
        if (next.Count != current.Count)
        {
            return false;
        }

        for (int i = 0; i < next.Count; i++)
        {
            if (!string.Equals(next[i].Letter, current[i].Letter, StringComparison.Ordinal)
                || next[i].Items.Count != current[i].Items.Count)
            {
                return false;
            }

            for (int j = 0; j < next[i].Items.Count; j++)
            {
                if (!ReferenceEquals(next[i].Items[j], current[i].Items[j]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static string ExtractSortLetter(string folded)
    {
        if (string.IsNullOrEmpty(folded))
        {
            return "#";
        }

        char ch = char.ToUpperInvariant(folded[0]);
        return ch is >= 'A' and <= 'Z'
            ? ch.ToString()
            : "#";
    }
}
