// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>
/// Facade of the Zalo-style Contacts workspace: tab state, snapshot refresh and relationship lookup over the
/// Friends list, Joined groups, and Friend requests / Group invitations projections.
/// </summary>
public sealed partial class ContactsViewModel : ObservableObject
{
    private readonly IContactWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<IReadOnlyList<ConversationLabelItem>> _labelsProvider;
    private readonly Action _onSnapshotApplied;
    private readonly ActionNotice _notice;

    // Reads overlap: they are numbered as they start, and an answer older than the one applied is dropped.
    private int _readsStarted;
    private int _readApplied;
    private int _readsRunning;
    private bool _lastReadFailed;
    private bool _closed;

    /// <summary>Initializes a new <see cref="ContactsViewModel"/>.</summary>
    public ContactsViewModel(
        IContactWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        Action<Action> post,
        Func<IReadOnlyList<ConversationRoomItem>> roomsProvider,
        Func<IReadOnlyList<ConversationLabelItem>> labelsProvider,
        Func<Guid, Task> onOpenDirectChat,
        Func<Guid, Task> onOpenMemberProfile,
        Func<Guid, Task> onOpenGroupRoom,
        Func<Guid, Task> onLeaveGroupRoom,
        Action onSnapshotApplied,
        Action<Guid, Action<byte[]>>? requestAvatar = null,
        Func<Guid, byte[]?>? tryGetAvatar = null,
        ActionNotice? notice = null)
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
        _labelsProvider = labelsProvider;
        _onSnapshotApplied = onSnapshotApplied;
        _notice = notice ?? new ActionNotice(localization);
        this.Placeholder = new LoadingPlaceholder(time, post);
        this.Placeholder.PropertyChanged += (_, _) => this.RaiseLoadState();

        ContactAvatarSource avatars = new(requestAvatar, tryGetAvatar);
        ContactLabelLookup labels = new(localization, roomsProvider, labelsProvider);
        this.Friends = new FriendsListViewModel(
            localization,
            time,
            labels,
            avatars,
            onOpenDirectChat,
            onOpenMemberProfile,
            this.RemoveFriendCoreAsync);
        this.Groups = new JoinedGroupsViewModel(
            localization,
            labels,
            avatars,
            roomsProvider,
            onOpenGroupRoom,
            onLeaveGroupRoom);
        this.Requests = new ContactRequestsViewModel(
            localization,
            time,
            avatars,
            onOpenDirectChat,
            this.RespondFriendRequestCoreAsync,
            this.CancelFriendRequestCoreAsync,
            this.RespondRoomInvitationCoreAsync);
        this.Requests.PropertyChanged += this.OnRequestsPropertyChanged;
    }

    /// <summary>Friends tab projection.</summary>
    public FriendsListViewModel Friends { get; }

    /// <summary>Joined groups tab projection.</summary>
    public JoinedGroupsViewModel Groups { get; }

    /// <summary>Friend requests and group invitations projections.</summary>
    public ContactRequestsViewModel Requests { get; }

    /// <summary>Available personal labels for filtering friends/groups.</summary>
    public ObservableRangeList<ConversationLabelItem> AvailableLabels { get; } = [];

    /// <summary>Currently active Contacts sub-navigation tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFriendsTab))]
    [NotifyPropertyChangedFor(nameof(IsGroupsTab))]
    [NotifyPropertyChangedFor(nameof(IsFriendRequestsTab))]
    [NotifyPropertyChangedFor(nameof(IsGroupInvitationsTab))]
    [NotifyPropertyChangedFor(nameof(IsSearchableTab))]
    [NotifyPropertyChangedFor(nameof(ActiveTabTitle))]
    public partial ContactsSubTab ActiveSubTab { get; set; } = ContactsSubTab.FriendsList;

    /// <summary>Total pending incoming friend requests + group invitations badge count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyPendingInvites))]
    [NotifyPropertyChangedFor(nameof(PendingTotalBadgeText))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    [NotifyPropertyChangedFor(nameof(MeTabAccessibleName))]
    public partial int PendingTotalCount { get; set; }

    /// <summary>True when any incoming friend request or group invitation is pending.</summary>
    public bool HasAnyPendingInvites => this.PendingTotalCount > 0;

    /// <summary>Formatted badge text for pending contacts requests/invitations.</summary>
    public string PendingTotalBadgeText => FormatBadge(this.PendingTotalCount);

    /// <summary>What opens the contacts, with the pending count when there is one.</summary>
    public string AccessibleName => this.FormatAccessibleName(_loc.MobileTabContacts, this.PendingTotalCount);

    /// <summary>The Me tab, with the pending count of the contacts it holds.</summary>
    public string MeTabAccessibleName => this.FormatAccessibleName(_loc.MobileTabMe, this.PendingTotalCount);

    /// <summary>True when Friends list tab is active.</summary>
    public bool IsFriendsTab => this.ActiveSubTab == ContactsSubTab.FriendsList;

    /// <summary>True when Joined groups tab is active.</summary>
    public bool IsGroupsTab => this.ActiveSubTab == ContactsSubTab.JoinedGroups;

    /// <summary>True when Friend requests tab is active.</summary>
    public bool IsFriendRequestsTab => this.ActiveSubTab == ContactsSubTab.FriendRequests;

    /// <summary>True when Group invitations tab is active.</summary>
    public bool IsGroupInvitationsTab => this.ActiveSubTab == ContactsSubTab.GroupInvitations;

    /// <summary>True when the active tab has a list that the compact header search box filters.</summary>
    public bool IsSearchableTab => this.IsFriendsTab || this.IsGroupsTab;

    /// <summary>Compact tab badge text for incoming friend requests.</summary>
    public string FriendRequestsBadgeText => FormatBadge(this.Requests.IncomingRequestsCount);

    /// <summary>Compact tab badge text for group invitations.</summary>
    public string GroupInvitationsBadgeText => FormatBadge(this.Requests.GroupInvitationsCount);

    /// <summary>Accessible name of the friend-requests tab, with the pending count when there is one.</summary>
    public string FriendRequestsAccessibleName
        => this.FormatAccessibleName(_loc.ContactsNavFriendRequests, this.Requests.IncomingRequestsCount);

    /// <summary>Accessible name of the group-invitations tab, with the pending count when there is one.</summary>
    public string GroupInvitationsAccessibleName
        => this.FormatAccessibleName(_loc.ContactsNavGroupInvitations, this.Requests.GroupInvitationsCount);

    /// <summary>Localized title for the active Contacts sub-tab header.</summary>
    public string ActiveTabTitle => this.ActiveSubTab switch
    {
        ContactsSubTab.FriendsList => _loc.ContactsNavFriends,
        ContactsSubTab.JoinedGroups => _loc.ContactsNavGroups,
        ContactsSubTab.FriendRequests => _loc.ContactsNavFriendRequests,
        ContactsSubTab.GroupInvitations => _loc.ContactsNavGroupInvitations,
        _ => _loc.ContactsNavFriends,
    };

    /// <summary>True once a contacts read of this session was answered: before that, nobody is known to be a stranger.</summary>
    public bool IsKnown { get; private set; }

    /// <summary>The wait for the first answer: the tabs show that they load while it is shown.</summary>
    public LoadingPlaceholder Placeholder { get; }

    /// <summary>True when the last read ended without an answer and the contacts are not known.</summary>
    public bool IsLoadFailed => !_closed && !this.IsKnown && _lastReadFailed;

    // Rows show at once. A tab with nothing to show waits until the placeholder has had its time.

    /// <summary>True while blocks stand where the friends will.</summary>
    public bool ShowsFriendsLoading => this.Placeholder.IsShown && this.Friends.HasNoFriends;

    /// <summary>True while the friend requests tab, or its received part, says that it loads.</summary>
    public bool ShowsReceivedLoading => this.Placeholder.IsShown && this.Requests.HasNoIncomingRequests;

    /// <summary>True while the sent part says that it loads; until the contacts are known the tab says it once.</summary>
    public bool ShowsSentLoading => this.Placeholder.IsShown && this.IsKnown && this.Requests.HasNoOutgoingRequests;

    /// <summary>True while the group invitations tab says that it loads.</summary>
    public bool ShowsInvitationsLoading => this.Placeholder.IsShown && this.Requests.HasNoGroupInvitations;

    /// <summary>True when it is known that there is no friend.</summary>
    public bool SaysNoFriends => this.CanSayNone && this.Friends.HasNoFriends;

    /// <summary>True when it is known that no friend request waits for an answer.</summary>
    public bool SaysNoIncomingRequests => this.CanSayNone && this.Requests.HasNoIncomingRequests;

    /// <summary>True when it is known that no friend request was sent.</summary>
    public bool SaysNoOutgoingRequests => this.CanSayNone && this.Requests.HasNoOutgoingRequests;

    /// <summary>True when it is known that there is no group invitation.</summary>
    public bool SaysNoGroupInvitations => this.CanSayNone && this.Requests.HasNoGroupInvitations;

    /// <summary>The heading of the friends, without a number until the contacts are known.</summary>
    public string FriendsHeading => this.IsKnown ? this.Friends.FriendsHeaderText : _loc.ContactsTabFriends;

    /// <summary>The heading of the group invitations, without a number until the contacts are known.</summary>
    public string GroupInvitationsHeading
        => this.IsKnown ? this.Requests.GroupInvitationsHeaderText : _loc.ContactsNavGroupInvitations;

    private bool CanSayNone => !_closed && this.IsKnown && !this.Placeholder.IsShown;

    /// <summary>
    /// Loads contacts, requests, and invitations from the active session. A read that was not answered keeps what the last one said.
    /// </summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        int read = ++_readsStarted;
        _readsRunning++;
        if (!this.IsKnown)
        {
            _lastReadFailed = false;
            this.Placeholder.Begin();
            this.RaiseLoadState();
        }

        try
        {
            ContactsSnapshot snapshot = await _session.LoadContactsAsync(ct).ConfigureAwait(true);
            if (!_closed && snapshot.IsAnswered && read > _readApplied)
            {
                _readApplied = read;
                this.IsKnown = true;
                this.Friends.Apply(snapshot.Friends);
                this.Requests.Apply(snapshot);
                this.PendingTotalCount = this.Requests.PendingTotalCount;
            }
        }
        finally
        {
            this.EndRead();
        }

        // An answer that comes after sign-out touches nothing of the closed workspace.
        if (_closed)
        {
            return;
        }

        // Also after a read that was not applied: the rooms may have been read again, and the views and the list show them.
        this.RebuildViews();
        _onSnapshotApplied();
    }

    /// <summary>
    /// Reads the contacts for their page. While they are not known the page itself says that the read failed, so no
    /// failure is let out to cover it with a notice; a cancellation goes on.
    /// </summary>
    public async Task ReadForPageAsync()
    {
        try
        {
            await this.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (!this.IsKnown && SessionCallGuard.IsFailure(exception))
        {
            SessionCallGuard.Record(exception);
        }
    }

    /// <summary>Takes the placeholder away for good: the workspace is closed.</summary>
    public void Close()
    {
        _closed = true;
        this.Placeholder.Close();
        this.RaiseLoadState();
    }

    private void EndRead()
    {
        _readsRunning--;
        if (this.IsKnown)
        {
            this.Placeholder.End();
        }
        else if (_readsRunning == 0)
        {
            _lastReadFailed = true;
            this.Placeholder.Stop();
        }

        this.RaiseLoadState();
    }

    private void RaiseLoadState()
    {
        this.OnPropertyChanged(nameof(this.IsKnown));
        this.OnPropertyChanged(nameof(this.IsLoadFailed));
        this.OnPropertyChanged(nameof(this.ShowsFriendsLoading));
        this.OnPropertyChanged(nameof(this.ShowsReceivedLoading));
        this.OnPropertyChanged(nameof(this.ShowsSentLoading));
        this.OnPropertyChanged(nameof(this.ShowsInvitationsLoading));
        this.OnPropertyChanged(nameof(this.SaysNoFriends));
        this.OnPropertyChanged(nameof(this.SaysNoIncomingRequests));
        this.OnPropertyChanged(nameof(this.SaysNoOutgoingRequests));
        this.OnPropertyChanged(nameof(this.SaysNoGroupInvitations));
        this.OnPropertyChanged(nameof(this.FriendsHeading));
        this.OnPropertyChanged(nameof(this.GroupInvitationsHeading));
    }

    /// <summary>Rebuilds filtered projections when rooms, labels, or locale change.</summary>
    public void RebuildViews()
    {
        this.AvailableLabels.ReplaceAll(_labelsProvider());
        this.Friends.Rebuild();
        this.Groups.Rebuild();
        this.Requests.Rebuild();
        this.RaiseLoadState();

        this.OnPropertyChanged(nameof(this.ActiveTabTitle));
        this.OnPropertyChanged(nameof(this.AccessibleName));
        this.OnPropertyChanged(nameof(this.MeTabAccessibleName));
        this.OnPropertyChanged(nameof(this.FriendRequestsAccessibleName));
        this.OnPropertyChanged(nameof(this.GroupInvitationsAccessibleName));
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="memberId"/> is an accepted friend.</summary>
    public bool IsFriend(Guid memberId) => this.Friends.IsFriend(memberId);

    /// <summary>
    /// Resolves the relationship and optional pending request ID for <paramref name="memberId"/>. Until the contacts are
    /// known it is <see cref="ContactRelationshipKind.Friend"/>, which offers and warns nothing.
    /// </summary>
    public (ContactRelationshipKind Kind, Guid? RequestId) GetRelationship(Guid memberId)
    {
        if (memberId == Guid.Empty)
        {
            return (ContactRelationshipKind.None, null);
        }

        if (!this.IsKnown || this.Friends.IsFriend(memberId))
        {
            return (ContactRelationshipKind.Friend, null);
        }

        return this.Requests.FindPendingRelationship(memberId);
    }

    private static string FormatBadge(int count)
        => count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);

    private string FormatAccessibleName(string label, int count)
        => count > 0 ? _loc.Format(nameof(LocalizationService.ContactsTabPendingFormat), label, count) : label;

    private void OnRequestsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ContactRequestsViewModel.IncomingRequestsCount))
        {
            this.OnPropertyChanged(nameof(this.FriendRequestsBadgeText));
            this.OnPropertyChanged(nameof(this.FriendRequestsAccessibleName));
        }
        else if (e.PropertyName == nameof(ContactRequestsViewModel.GroupInvitationsCount))
        {
            this.OnPropertyChanged(nameof(this.GroupInvitationsBadgeText));
            this.OnPropertyChanged(nameof(this.GroupInvitationsAccessibleName));
        }
    }

    // Once however often it is pressed: a read that runs answers for the press too.
    [RelayCommand]
    private Task RetryLoadAsync()
        => _readsRunning > 0 ? Task.CompletedTask : this.ReadForPageAsync();

    [RelayCommand]
    private void SelectSubTab(ContactsSubTab tab) => this.ActiveSubTab = tab;

    private Task RemoveFriendCoreAsync(Guid peerMemberId)
        => this.ChangeAsync(() => _session.RemoveFriendAsync(peerMemberId));

    private Task RespondFriendRequestCoreAsync(Guid requestId, bool accept)
        => this.ChangeAsync(() => _session.RespondFriendRequestAsync(requestId, accept));

    private Task CancelFriendRequestCoreAsync(Guid requestId)
        => this.ChangeAsync(() => _session.CancelFriendRequestAsync(requestId));

    private Task RespondRoomInvitationCoreAsync(Guid invitationId, bool accept)
        => this.ChangeAsync(() => _session.RespondRoomInvitationAsync(invitationId, accept));

    private async Task ChangeAsync(Func<Task<OpStatus>> change)
    {
        if (await _notice.RunAsync(change).ConfigureAwait(true))
        {
            // The change is stored: a list that cannot be read again is not a refused change.
            _ = await SessionCallGuard
                .RunAsync(
                    async () =>
                    {
                        await this.RefreshAsync().ConfigureAwait(true);
                        return true;
                    },
                    false)
                .ConfigureAwait(true);
        }
    }
}
