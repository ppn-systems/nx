// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>Friend requests (received and sent) and group invitations projections of the Contacts workspace.</summary>
public sealed partial class ContactRequestsViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly ContactAvatarSource _avatars;
    private readonly Func<Guid, Task> _onOpenDirectChat;
    private readonly Func<Guid, bool, Task> _onRespondFriendRequest;
    private readonly Func<Guid, Task> _onCancelFriendRequest;
    private readonly Func<Guid, bool, Task> _onRespondRoomInvitation;

    private readonly List<FriendRequestItem> _allIncoming = [];
    private readonly List<FriendRequestItem> _allOutgoing = [];
    private readonly List<RoomInvitationItem> _allInvitations = [];

    internal ContactRequestsViewModel(
        LocalizationService localization,
        TimeProvider time,
        ContactAvatarSource avatars,
        Func<Guid, Task> onOpenDirectChat,
        Func<Guid, bool, Task> onRespondFriendRequest,
        Func<Guid, Task> onCancelFriendRequest,
        Func<Guid, bool, Task> onRespondRoomInvitation)
    {
        _loc = localization;
        _time = time;
        _avatars = avatars;
        _onOpenDirectChat = onOpenDirectChat;
        _onRespondFriendRequest = onRespondFriendRequest;
        _onCancelFriendRequest = onCancelFriendRequest;
        _onRespondRoomInvitation = onRespondRoomInvitation;
    }

    /// <summary>Pending incoming friend requests.</summary>
    public ObservableRangeList<FriendRequestItemViewModel> IncomingRequests { get; } = [];

    /// <summary>Pending outgoing friend requests.</summary>
    public ObservableRangeList<FriendRequestItemViewModel> OutgoingRequests { get; } = [];

    /// <summary>Pending group invitations.</summary>
    public ObservableRangeList<RoomInvitationItemViewModel> GroupInvitations { get; } = [];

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

    /// <summary>Total pending incoming friend requests plus group invitations.</summary>
    public int PendingTotalCount => this.IncomingRequestsCount + this.GroupInvitationsCount;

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

    /// <summary>Localized incoming requests header with count.</summary>
    public string RequestsReceivedHeaderText => _loc.Format("ContactsRequestsReceivedFormat", this.IncomingRequestsCount);

    /// <summary>Localized outgoing requests header with count.</summary>
    public string RequestsSentHeaderText => _loc.Format("ContactsRequestsSentFormat", this.OutgoingRequestsCount);

    /// <summary>Localized group invitations header with count.</summary>
    public string GroupInvitationsHeaderText => _loc.Format("ContactsGroupInvitesCountFormat", this.GroupInvitationsCount);

    /// <summary>Replaces the pending requests and invitations from <paramref name="snapshot"/> without rebuilding.</summary>
    internal void Apply(ContactsSnapshot snapshot)
    {
        _allIncoming.Clear();
        _allIncoming.AddRange(snapshot.IncomingRequests);

        _allOutgoing.Clear();
        _allOutgoing.AddRange(snapshot.OutgoingRequests);

        _allInvitations.Clear();
        _allInvitations.AddRange(snapshot.RoomInvitations);

        this.IncomingRequestsCount = _allIncoming.Count;
        this.OutgoingRequestsCount = _allOutgoing.Count;
        this.GroupInvitationsCount = _allInvitations.Count;
    }

    /// <summary>Rebuilds the projections and re-raises their localized headers.</summary>
    internal void Rebuild()
    {
        this.RebuildRequests();
        this.RebuildGroupInvitations();

        this.OnPropertyChanged(nameof(this.RequestsReceivedHeaderText));
        this.OnPropertyChanged(nameof(this.RequestsSentHeaderText));
        this.OnPropertyChanged(nameof(this.GroupInvitationsHeaderText));
    }

    /// <summary>Resolves a pending incoming or outgoing request for <paramref name="memberId"/>.</summary>
    internal (ContactRelationshipKind Kind, Guid? RequestId) FindPendingRelationship(Guid memberId)
    {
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

    private void RebuildRequests()
    {
        DateTimeOffset now = _time.GetUtcNow();
        List<FriendRequestItemViewModel> incoming = new(_allIncoming.Count);
        for (int i = 0; i < _allIncoming.Count; i++)
        {
            FriendRequestItem r = _allIncoming[i];
            incoming.Add(this.WithAvatar(r.PeerAvatarObjectId, new FriendRequestItemViewModel(
                r.RequestId,
                r.PeerMemberId,
                r.PeerDisplayName,
                this.FormatRequestSubtitle(r, now),
                r.Greeting,
                r.AvatarColorIndex,
                _loc,
                _onRespondFriendRequest,
                onOpenChat: _onOpenDirectChat)));
        }

        List<FriendRequestItemViewModel> outgoing = new(_allOutgoing.Count);
        for (int i = 0; i < _allOutgoing.Count; i++)
        {
            FriendRequestItem r = _allOutgoing[i];
            outgoing.Add(this.WithAvatar(r.PeerAvatarObjectId, new FriendRequestItemViewModel(
                r.RequestId,
                r.PeerMemberId,
                r.PeerDisplayName,
                RelativeTimeFormatter.FormatShort(r.CreatedAtUtc, now, _loc),
                r.Greeting,
                r.AvatarColorIndex,
                _loc,
                onCancel: _onCancelFriendRequest,
                onOpenChat: _onOpenDirectChat)));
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
            RoomInvitationItemViewModel item = new(
                inv.InvitationId,
                inv.RoomName,
                subtitle,
                inv.AvatarColorIndex,
                _loc,
                _onRespondRoomInvitation);
            _avatars.RequestInto(inv.RoomAvatarObjectId, b => item.AvatarBytes = b);
            items.Add(item);
        }

        this.GroupInvitations.ReplaceAll(items);
    }

    private FriendRequestItemViewModel WithAvatar(Guid objectId, FriendRequestItemViewModel item)
    {
        // A picture already loaded is handed over at once.
        _avatars.RequestInto(objectId, b => item.AvatarBytes = b);
        return item;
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
}
