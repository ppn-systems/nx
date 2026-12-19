// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// ViewModel managing the Zalo-style Contacts workspace:
/// Friends list, Joined groups, Friend requests (received &amp; sent), and Group invitations.
/// </summary>
public sealed partial class ContactsViewModel : ObservableObject
{
    private readonly IContactWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<IReadOnlyList<ConversationRoomItem>> _roomsProvider;
    private readonly Func<IReadOnlyList<ConversationLabelItem>> _labelsProvider;
    private readonly Func<Guid, Task> _onOpenDirectChat;
    private readonly Func<Guid, Task> _onOpenMemberProfile;
    private readonly Func<Guid, Task> _onOpenGroupRoom;
    private readonly Func<Guid, Task> _onLeaveGroupRoom;
    private readonly Action _onSnapshotApplied;
    private readonly Action<Guid, Action<byte[]>>? _requestAvatar;
    private readonly Func<Guid, byte[]?>? _tryGetAvatar;

    private readonly List<FriendContactItem> _allFriends = [];
    private readonly List<FriendRequestItem> _allIncoming = [];
    private readonly List<FriendRequestItem> _allOutgoing = [];
    private readonly List<RoomInvitationItem> _allInvitations = [];
    private readonly HashSet<Guid> _friendIdSet = [];
    private readonly Dictionary<Guid, FriendKeys> _friendKeys = [];
    private readonly Dictionary<Guid, FriendRow> _friendRows = [];
    private readonly Dictionary<string, ContactAlphaHeaderRowViewModel> _headerRows = new(StringComparer.Ordinal);
    private CancellationTokenSource? _friendsSearchCts;
    private int _refreshEpoch;

    /// <summary>Debounce window applied to non-empty Friends search queries.</summary>
    public static readonly TimeSpan FriendsSearchDebounce = TimeSpan.FromMilliseconds(150);

    private readonly record struct FriendKeys(string Name, string Email, string Letter);

    private sealed class FriendRow(FriendContactItem source, FriendContactItemViewModel item, int requestedEpoch)
    {
        public FriendContactItem Source { get; } = source;

        public FriendContactItemViewModel Item { get; } = item;

        public int RequestedEpoch { get; set; } = requestedEpoch;
    }

    /// <summary>Initializes a new <see cref="ContactsViewModel"/>.</summary>
    public ContactsViewModel(
        IContactWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        Func<IReadOnlyList<ConversationRoomItem>> roomsProvider,
        Func<IReadOnlyList<ConversationLabelItem>> labelsProvider,
        Func<Guid, Task> onOpenDirectChat,
        Func<Guid, Task> onOpenMemberProfile,
        Func<Guid, Task> onOpenGroupRoom,
        Func<Guid, Task> onLeaveGroupRoom,
        Action onSnapshotApplied,
        Action<Guid, Action<byte[]>>? requestAvatar = null,
        Func<Guid, byte[]?>? tryGetAvatar = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(roomsProvider);
        ArgumentNullException.ThrowIfNull(labelsProvider);
        ArgumentNullException.ThrowIfNull(onOpenDirectChat);
        ArgumentNullException.ThrowIfNull(onOpenMemberProfile);
        ArgumentNullException.ThrowIfNull(onOpenGroupRoom);
        ArgumentNullException.ThrowIfNull(onLeaveGroupRoom);
        ArgumentNullException.ThrowIfNull(onSnapshotApplied);

        _session = session;
        _loc = localization;
        _time = time;
        _roomsProvider = roomsProvider;
        _labelsProvider = labelsProvider;
        _onOpenDirectChat = onOpenDirectChat;
        _onOpenMemberProfile = onOpenMemberProfile;
        _onOpenGroupRoom = onOpenGroupRoom;
        _onLeaveGroupRoom = onLeaveGroupRoom;
        _requestAvatar = requestAvatar;
        _tryGetAvatar = tryGetAvatar;
        _onSnapshotApplied = onSnapshotApplied;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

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

    /// <summary>Raised when the View should scroll the mobile Contacts list to a specific alphabet group.</summary>
    public event Action<ContactAlphaGroupViewModel>? ScrollToAlphaGroupRequested;

    /// <summary>Joined groups and channels.</summary>
    public ObservableRangeList<JoinedGroupContactItemViewModel> JoinedGroups { get; } = [];

    /// <summary>Pending incoming friend requests.</summary>
    public ObservableRangeList<FriendRequestItemViewModel> IncomingRequests { get; } = [];

    /// <summary>Pending outgoing friend requests.</summary>
    public ObservableRangeList<FriendRequestItemViewModel> OutgoingRequests { get; } = [];

    /// <summary>Pending group invitations.</summary>
    public ObservableRangeList<RoomInvitationItemViewModel> GroupInvitations { get; } = [];

    /// <summary>Available personal labels for filtering friends/groups.</summary>
    public ObservableRangeList<ConversationLabelItem> AvailableLabels { get; } = [];

    /// <summary>Currently active Contacts sub-navigation tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFriendsTab))]
    [NotifyPropertyChangedFor(nameof(IsGroupsTab))]
    [NotifyPropertyChangedFor(nameof(IsFriendRequestsTab))]
    [NotifyPropertyChangedFor(nameof(IsGroupInvitationsTab))]
    [NotifyPropertyChangedFor(nameof(ActiveTabTitle))]
    public partial ContactsSubTab ActiveSubTab { get; set; } = ContactsSubTab.FriendsList;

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

    /// <summary>Search query in Joined groups.</summary>
    [ObservableProperty]
    public partial string GroupsSearchQuery { get; set; } = string.Empty;

    /// <summary>When true, sorts joined groups by Name (A-Z) instead of Last updated.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupsSortLabel))]
    public partial bool IsGroupsSortByName { get; set; }

    /// <summary>Selected label filter for Joined groups, or <see langword="null"/> for All.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupsFilterLabel))]
    public partial Guid? SelectedGroupsLabelFilterId { get; set; }

    /// <summary>Total accepted friends count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FriendsHeaderText))]
    public partial int TotalFriendsCount { get; set; }

    /// <summary>Total joined groups count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupsHeaderText))]
    public partial int TotalGroupsCount { get; set; }

    /// <summary>Pending incoming requests count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RequestsReceivedHeaderText))]
    [NotifyPropertyChangedFor(nameof(HasNoIncomingRequests))]
    [NotifyPropertyChangedFor(nameof(HasPendingFriendRequests))]
    public partial int IncomingRequestsCount { get; set; }

    /// <summary>Pending outgoing requests count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RequestsSentHeaderText))]
    [NotifyPropertyChangedFor(nameof(HasNoOutgoingRequests))]
    public partial int OutgoingRequestsCount { get; set; }

    /// <summary>Pending group invitations count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupInvitationsHeaderText))]
    [NotifyPropertyChangedFor(nameof(HasNoGroupInvitations))]
    [NotifyPropertyChangedFor(nameof(HasPendingGroupInvitations))]
    public partial int GroupInvitationsCount { get; set; }

    /// <summary>Total pending incoming friend requests + group invitations badge count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyPendingInvites))]
    [NotifyPropertyChangedFor(nameof(PendingTotalBadgeText))]
    public partial int PendingTotalCount { get; set; }

    /// <summary>True when any incoming friend request or group invitation is pending.</summary>
    public bool HasAnyPendingInvites => this.PendingTotalCount > 0;

    /// <summary>Formatted badge text for pending contacts requests/invitations.</summary>
    public string PendingTotalBadgeText => this.PendingTotalCount > 99 ? "99+" : this.PendingTotalCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>True when Friends list tab is active.</summary>
    public bool IsFriendsTab => this.ActiveSubTab == ContactsSubTab.FriendsList;

    /// <summary>True when Joined groups tab is active.</summary>
    public bool IsGroupsTab => this.ActiveSubTab == ContactsSubTab.JoinedGroups;

    /// <summary>True when Friend requests tab is active.</summary>
    public bool IsFriendRequestsTab => this.ActiveSubTab == ContactsSubTab.FriendRequests;

    /// <summary>True when Group invitations tab is active.</summary>
    public bool IsGroupInvitationsTab => this.ActiveSubTab == ContactsSubTab.GroupInvitations;

    /// <summary>True when there are no matching friends.</summary>
    public bool HasNoFilteredFriends => this.FriendGroups.Count == 0;

    /// <summary>True when there are no matching joined groups.</summary>
    public bool HasNoFilteredGroups => this.JoinedGroups.Count == 0;

    /// <summary>True when there are no pending incoming friend requests.</summary>
    public bool HasNoIncomingRequests => this.IncomingRequestsCount == 0;

    /// <summary>True when there are no pending outgoing friend requests.</summary>
    public bool HasNoOutgoingRequests => this.OutgoingRequestsCount == 0;

    /// <summary>True when there are no pending group invitations.</summary>
    public bool HasNoGroupInvitations => this.GroupInvitationsCount == 0;

    /// <summary>True when incoming friend requests badge should be displayed.</summary>
    public bool HasPendingFriendRequests => this.IncomingRequestsCount > 0;

    /// <summary>True when pending group invitations badge should be displayed.</summary>
    public bool HasPendingGroupInvitations => this.GroupInvitationsCount > 0;

    /// <summary>Localized title for the active Contacts sub-tab header.</summary>
    public string ActiveTabTitle => this.ActiveSubTab switch
    {
        ContactsSubTab.FriendsList => _loc.ContactsNavFriends,
        ContactsSubTab.JoinedGroups => _loc.ContactsNavGroups,
        ContactsSubTab.FriendRequests => _loc.ContactsNavFriendRequests,
        ContactsSubTab.GroupInvitations => _loc.ContactsNavGroupInvitations,
        _ => _loc.ContactsNavFriends,
    };

    /// <summary>Localized friends section header with count.</summary>
    public string FriendsHeaderText => _loc.Format("ContactsFriendsCountFormat", this.TotalFriendsCount);

    /// <summary>Localized groups section header with count.</summary>
    public string GroupsHeaderText => _loc.Format("ContactsGroupsCountFormat", this.TotalGroupsCount);

    /// <summary>Localized incoming requests header with count.</summary>
    public string RequestsReceivedHeaderText => _loc.Format("ContactsRequestsReceivedFormat", this.IncomingRequestsCount);

    /// <summary>Localized outgoing requests header with count.</summary>
    public string RequestsSentHeaderText => _loc.Format("ContactsRequestsSentFormat", this.OutgoingRequestsCount);

    /// <summary>Localized group invitations header with count.</summary>
    public string GroupInvitationsHeaderText => _loc.Format("ContactsGroupInvitesCountFormat", this.GroupInvitationsCount);

    /// <summary>Localized active friends sort button label.</summary>
    public string FriendsSortLabel => this.IsFriendsSortDescending ? _loc.ContactsSortNameDesc : _loc.ContactsSortNameAsc;

    /// <summary>Localized active groups sort button label.</summary>
    public string GroupsSortLabel => this.IsGroupsSortByName ? _loc.ContactsSortNameAsc : _loc.ContactsSortActivityDesc;

    /// <summary>Localized active friends filter button label.</summary>
    public string FriendsFilterLabel => this.ResolveFilterLabel(this.SelectedFriendsLabelFilterId);

    /// <summary>Localized active groups filter button label.</summary>
    public string GroupsFilterLabel => this.ResolveFilterLabel(this.SelectedGroupsLabelFilterId);

    /// <summary>Loads contacts, requests, and invitations from the active session.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        ContactsSnapshot snapshot = await _session.LoadContactsAsync(ct).ConfigureAwait(true);

        _allFriends.Clear();
        _allFriends.AddRange(snapshot.Friends);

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

        _allIncoming.Clear();
        _allIncoming.AddRange(snapshot.IncomingRequests);

        _allOutgoing.Clear();
        _allOutgoing.AddRange(snapshot.OutgoingRequests);

        _allInvitations.Clear();
        _allInvitations.AddRange(snapshot.RoomInvitations);

        this.TotalFriendsCount = _allFriends.Count;
        this.IncomingRequestsCount = _allIncoming.Count;
        this.OutgoingRequestsCount = _allOutgoing.Count;
        this.GroupInvitationsCount = _allInvitations.Count;
        this.PendingTotalCount = _allIncoming.Count + _allInvitations.Count;

        this.RebuildViews();
        _onSnapshotApplied();
    }

    /// <summary>Rebuilds filtered projections when rooms, labels, or locale change.</summary>
    public void RebuildViews()
    {
        this.CancelFriendsSearchDebounce();
        this.AvailableLabels.ReplaceAll(_labelsProvider());
        this.RebuildFriendGroups();
        this.RebuildJoinedGroups();
        this.RebuildRequests();
        this.RebuildGroupInvitations();

        this.OnPropertyChanged(nameof(this.ActiveTabTitle));
        this.OnPropertyChanged(nameof(this.FriendsHeaderText));
        this.OnPropertyChanged(nameof(this.GroupsHeaderText));
        this.OnPropertyChanged(nameof(this.RequestsReceivedHeaderText));
        this.OnPropertyChanged(nameof(this.RequestsSentHeaderText));
        this.OnPropertyChanged(nameof(this.GroupInvitationsHeaderText));
        this.OnPropertyChanged(nameof(this.FriendsSortLabel));
        this.OnPropertyChanged(nameof(this.GroupsSortLabel));
        this.OnPropertyChanged(nameof(this.FriendsFilterLabel));
        this.OnPropertyChanged(nameof(this.GroupsFilterLabel));
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="memberId"/> is an accepted friend.</summary>
    public bool IsFriend(Guid memberId)
        => memberId != Guid.Empty && _friendIdSet.Contains(memberId);

    /// <summary>Resolves the relationship and optional pending request ID for <paramref name="memberId"/>.</summary>
    public (ContactRelationshipKind Kind, Guid? RequestId) GetRelationship(Guid memberId)
    {
        if (memberId == Guid.Empty)
        {
            return (ContactRelationshipKind.None, null);
        }

        if (_friendIdSet.Contains(memberId))
        {
            return (ContactRelationshipKind.Friend, null);
        }

        for (int i = 0; i < _allIncoming.Count; i++)
        {
            if (_allIncoming[i].PeerMemberId == memberId)
            {
                return (ContactRelationshipKind.PendingIncoming, _allIncoming[i].RequestId);
            }
        }

        for (int i = 0; i < _allOutgoing.Count; i++)
        {
            if (_allOutgoing[i].PeerMemberId == memberId)
            {
                return (ContactRelationshipKind.PendingOutgoing, _allOutgoing[i].RequestId);
            }
        }

        return (ContactRelationshipKind.None, null);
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

    partial void OnGroupsSearchQueryChanged(string value)
    {
        _ = value;
        this.RebuildJoinedGroups();
    }

    [RelayCommand]
    private void SelectSubTab(ContactsSubTab tab) => this.ActiveSubTab = tab;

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

    [RelayCommand]
    private void ToggleGroupsSort()
    {
        this.IsGroupsSortByName = !this.IsGroupsSortByName;
        this.RebuildJoinedGroups();
    }

    [RelayCommand]
    private void SelectGroupsLabelFilter(Guid? labelId)
    {
        this.SelectedGroupsLabelFilterId = labelId;
        this.RebuildJoinedGroups();
    }

    private async Task RemoveFriendCoreAsync(Guid peerMemberId)
    {
        OpStatus status = await _session.RemoveFriendAsync(peerMemberId).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.RefreshAsync().ConfigureAwait(true);
        }
    }

    private async Task RespondFriendRequestCoreAsync(Guid requestId, bool accept)
    {
        OpStatus status = await _session.RespondFriendRequestAsync(requestId, accept).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.RefreshAsync().ConfigureAwait(true);
        }
    }

    private async Task CancelFriendRequestCoreAsync(Guid requestId)
    {
        OpStatus status = await _session.CancelFriendRequestAsync(requestId).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.RefreshAsync().ConfigureAwait(true);
        }
    }

    private async Task RespondRoomInvitationCoreAsync(Guid invitationId, bool accept)
    {
        OpStatus status = await _session.RespondRoomInvitationAsync(invitationId, accept).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.RefreshAsync().ConfigureAwait(true);
        }
    }

    private void RebuildFriendGroups()
    {
        HashSet<Guid>? labelPeerIds = this.ResolveFriendIdsForLabel(this.SelectedFriendsLabelFilterId);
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
                byte[]? cached = f.AvatarBytes ?? this.TryGetCachedAvatar(f.AvatarObjectId);
                if (cached is not null)
                {
                    existing.AvatarBytes = cached;
                }
                else if (row.RequestedEpoch != _refreshEpoch)
                {
                    row.RequestedEpoch = _refreshEpoch;
                    this.RequestAvatarInto(f.AvatarObjectId, b => existing.AvatarBytes = b);
                }
            }

            return existing;
        }

        FriendContactItemViewModel created = new(
            f.MemberId,
            f.DisplayName,
            f.Email,
            f.AvatarColorIndex,
            f.AvatarBytes ?? this.TryGetCachedAvatar(f.AvatarObjectId),
            _loc,
            _onOpenDirectChat,
            _onOpenMemberProfile,
            this.RemoveFriendCoreAsync);
        _friendRows[f.MemberId] = new FriendRow(f, created, _refreshEpoch);
        if (created.AvatarBytes is null)
        {
            this.RequestAvatarInto(f.AvatarObjectId, b => created.AvatarBytes = b);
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

    private void RebuildJoinedGroups()
    {
        IReadOnlyList<ConversationRoomItem> rooms = _roomsProvider();
        IReadOnlyList<ConversationLabelItem> labels = _labelsProvider();

        HashSet<Guid>? labelRoomFilter = null;
        if (this.SelectedGroupsLabelFilterId is { } filterLabelId)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                if (labels[i].LabelId == filterLabelId)
                {
                    labelRoomFilter = [.. labels[i].RoomIds];
                    break;
                }
            }
        }

        List<ConversationRoomItem> groups = [];
        int totalGroups = 0;
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem r = rooms[i];
            if (r.Section != WorkspaceSection.InternalChat
                || r.Kind is not (ConversationKind.PublicChannel or ConversationKind.PrivateChannel))
            {
                continue;
            }

            totalGroups++;
            if (labelRoomFilter is not null && !labelRoomFilter.Contains(r.RoomId))
            {
                continue;
            }

            if (!VietnameseTextFolder.ContainsFolded(r.Title, this.GroupsSearchQuery))
            {
                continue;
            }

            groups.Add(r);
        }

        this.TotalGroupsCount = totalGroups;

        groups.Sort((a, b) => this.IsGroupsSortByName
            ? string.Compare(
                VietnameseTextFolder.Fold(a.Title),
                VietnameseTextFolder.Fold(b.Title),
                StringComparison.OrdinalIgnoreCase)
            : b.LastActivityAtUtc.CompareTo(a.LastActivityAtUtc));

        List<JoinedGroupContactItemViewModel> items = new(groups.Count);
        for (int i = 0; i < groups.Count; i++)
        {
            ConversationRoomItem g = groups[i];
            bool hasLabel = TryFindPrimaryLabel(g.RoomId, labels, out int labelColor, out string labelName);
            JoinedGroupContactItemViewModel groupItem = new(
                g.RoomId,
                g.Title,
                _loc.FormatMemberCount(g.MemberCount),
                g.AvatarColorIndex,
                g.AvatarBytes ?? this.TryGetCachedAvatar(g.AvatarObjectId),
                hasLabel,
                labelColor,
                labelName,
                _loc,
                _onOpenGroupRoom,
                _onLeaveGroupRoom);
            if (groupItem.AvatarBytes is null)
            {
                this.RequestAvatarInto(g.AvatarObjectId, b => groupItem.AvatarBytes = b);
            }

            items.Add(groupItem);
        }

        this.JoinedGroups.ReplaceAll(items);
        this.OnPropertyChanged(nameof(this.HasNoFilteredGroups));
    }

    private byte[]? TryGetCachedAvatar(Guid objectId)
        => objectId == Guid.Empty ? null : _tryGetAvatar?.Invoke(objectId);

    private void RequestAvatarInto(Guid objectId, Action<byte[]> onReady)
    {
        if (objectId != Guid.Empty)
        {
            _requestAvatar?.Invoke(objectId, onReady);
        }
    }

    private void RebuildRequests()
    {
        DateTimeOffset now = _time.GetUtcNow();
        List<FriendRequestItemViewModel> incoming = new(_allIncoming.Count);
        for (int i = 0; i < _allIncoming.Count; i++)
        {
            FriendRequestItem r = _allIncoming[i];
            incoming.Add(new FriendRequestItemViewModel(
                r.RequestId,
                r.PeerMemberId,
                r.PeerDisplayName,
                this.FormatRequestSubtitle(r, now),
                r.Greeting,
                isIncoming: true,
                r.AvatarColorIndex,
                _loc,
                this.RespondFriendRequestCoreAsync,
                onOpenChat: _onOpenDirectChat));
        }

        List<FriendRequestItemViewModel> outgoing = new(_allOutgoing.Count);
        for (int i = 0; i < _allOutgoing.Count; i++)
        {
            FriendRequestItem r = _allOutgoing[i];
            outgoing.Add(new FriendRequestItemViewModel(
                r.RequestId,
                r.PeerMemberId,
                r.PeerDisplayName,
                RelativeTimeFormatter.FormatShort(r.CreatedAtUtc, now, _loc),
                r.Greeting,
                isIncoming: false,
                r.AvatarColorIndex,
                _loc,
                onCancel: this.CancelFriendRequestCoreAsync,
                onOpenChat: _onOpenDirectChat));
        }

        this.IncomingRequests.ReplaceAll(incoming);
        this.OutgoingRequests.ReplaceAll(outgoing);
    }

    private void RebuildGroupInvitations()
    {
        DateTimeOffset now = _time.GetUtcNow();
        List<RoomInvitationItemViewModel> items = new(_allInvitations.Count);
        for (int i = 0; i < _allInvitations.Count; i++)
        {
            RoomInvitationItem inv = _allInvitations[i];
            string subtitle = _loc.Format(
                "ContactsInvitedByFormat",
                inv.InviterDisplayName,
                RelativeTimeFormatter.FormatShort(inv.CreatedAtUtc, now, _loc));
            items.Add(new RoomInvitationItemViewModel(
                inv.InvitationId,
                inv.RoomId,
                inv.RoomName,
                subtitle,
                inv.AvatarColorIndex,
                _loc,
                this.RespondRoomInvitationCoreAsync));
        }

        this.GroupInvitations.ReplaceAll(items);
    }

    private HashSet<Guid>? ResolveFriendIdsForLabel(Guid? labelId)
    {
        if (labelId is null)
        {
            return null;
        }

        IReadOnlyList<ConversationLabelItem> labels = _labelsProvider();
        HashSet<Guid> targetRooms = [];
        for (int i = 0; i < labels.Count; i++)
        {
            if (labels[i].LabelId == labelId.Value)
            {
                for (int r = 0; r < labels[i].RoomIds.Count; r++)
                {
                    _ = targetRooms.Add(labels[i].RoomIds[r]);
                }

                break;
            }
        }

        HashSet<Guid> peerIds = [];
        IReadOnlyList<ConversationRoomItem> rooms = _roomsProvider();
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem room = rooms[i];
            if (room.Kind == ConversationKind.Direct
                && room.PeerMemberId != Guid.Empty
                && targetRooms.Contains(room.RoomId))
            {
                _ = peerIds.Add(room.PeerMemberId);
            }
        }

        return peerIds;
    }

    private string ResolveFilterLabel(Guid? labelId)
    {
        if (labelId is null)
        {
            return _loc.ContactsFilterAll;
        }

        IReadOnlyList<ConversationLabelItem> labels = _labelsProvider();
        for (int i = 0; i < labels.Count; i++)
        {
            if (labels[i].LabelId == labelId.Value)
            {
                return _loc.Format("ContactsFilterByLabelFormat", labels[i].Name);
            }
        }

        return _loc.ContactsFilterAll;
    }

    private string FormatRequestSubtitle(FriendRequestItem request, DateTimeOffset nowUtc)
    {
        string dateText = RelativeTimeFormatter.FormatShort(request.CreatedAtUtc, nowUtc, _loc);
        string sourceText = request.Source switch
        {
            "directory" => _loc.Get("ContactsSourceDirectory"),
            "chat" => _loc.Get("ContactsSourceChat"),
            "profile" => _loc.Get("ContactsSourceProfile"),
            _ => string.Empty,
        };

        return string.IsNullOrEmpty(sourceText)
            ? dateText
            : string.Create(CultureInfo.InvariantCulture, $"{dateText} - {sourceText}");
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

    private static bool TryFindPrimaryLabel(
        Guid roomId,
        IReadOnlyList<ConversationLabelItem> labels,
        out int colorIndex,
        out string labelName)
    {
        for (int i = 0; i < labels.Count; i++)
        {
            ConversationLabelItem label = labels[i];
            for (int j = 0; j < label.RoomIds.Count; j++)
            {
                if (label.RoomIds[j] == roomId)
                {
                    colorIndex = label.ColorIndex;
                    labelName = label.Name;
                    return true;
                }
            }
        }

        colorIndex = 0;
        labelName = string.Empty;
        return false;
    }
}
