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
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Rooms;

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

    /// <summary>
    /// Loads contacts, requests, and invitations from the active session. A read that was not answered keeps what the last one said.
    /// </summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        ContactsSnapshot snapshot = await _session.LoadContactsAsync(ct).ConfigureAwait(true);
        if (snapshot.IsAnswered)
        {
            this.IsKnown = true;
            this.Friends.Apply(snapshot.Friends);
            this.Requests.Apply(snapshot);
            this.PendingTotalCount = this.Requests.PendingTotalCount;
        }

        // Also after a read that was not answered: the rooms may have been read again, and the views and the list show them.
        this.RebuildViews();
        _onSnapshotApplied();
    }

    /// <summary>Rebuilds filtered projections when rooms, labels, or locale change.</summary>
    public void RebuildViews()
    {
        this.AvailableLabels.ReplaceAll(_labelsProvider());
        this.Friends.Rebuild();
        this.Groups.Rebuild();
        this.Requests.Rebuild();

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
        => count > 0 ? _loc.Format("ContactsTabPendingFormat", label, count) : label;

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
            _ = await SaveCall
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
