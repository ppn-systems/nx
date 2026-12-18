// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private bool _strangerMessageBlocked;

    /// <summary>True when <see cref="ActiveSection"/> is <see cref="WorkspaceSection.Contacts"/>.</summary>
    public bool IsContactsSection => this.ActiveSection == WorkspaceSection.Contacts;

    /// <summary>Pending incoming friend requests + group invitations count for the left rail badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingContactsBadge))]
    public partial int PendingContactsBadgeCount { get; set; }

    /// <summary>True when there are pending friend requests or group invitations.</summary>
    public bool HasPendingContactsBadge => this.PendingContactsBadgeCount > 0;

    /// <summary>True when the sidebar is currently filtering to Stranger 1-1 direct conversations.</summary>
    [ObservableProperty]
    public partial bool IsStrangersFilterActive { get; set; }

    /// <summary>True when at least one Stranger 1-1 conversation exists in Internal Chat.</summary>
    [ObservableProperty]
    public partial bool HasStrangerConversations { get; set; }

    /// <summary>True when the virtual <c>Messages from strangers</c> row should be shown in the sidebar.</summary>
    [ObservableProperty]
    public partial bool ShowStrangersSummaryRow { get; set; }

    /// <summary>Short timestamp of the most recent Stranger 1-1 conversation activity.</summary>
    [ObservableProperty]
    public partial string StrangersSummaryTimestampText { get; set; } = string.Empty;

    /// <summary>Total unread count across all Stranger 1-1 conversations.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStrangersSummaryUnread))]
    [NotifyPropertyChangedFor(nameof(StrangersSummaryUnreadBadgeText))]
    public partial int StrangersSummaryUnreadCount { get; set; }

    /// <summary>True when unread stranger messages exist.</summary>
    public bool HasStrangersSummaryUnread => this.StrangersSummaryUnreadCount > 0;

    /// <summary>Formatted unread badge text for the <c>Messages from strangers</c> row.</summary>
    public string StrangersSummaryUnreadBadgeText => Core.Text.BadgeTextFormatter.FormatUnread(this.StrangersSummaryUnreadCount);

    /// <summary>Optional greeting message input inside the Add Friend / New Direct Chat modal.</summary>
    [ObservableProperty]
    public partial string FriendRequestGreeting { get; set; } = string.Empty;

    /// <summary>Relationship state of the active 1-1 direct conversation peer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStrangerBanner))]
    [NotifyPropertyChangedFor(nameof(IsActivePeerUnconnected))]
    [NotifyPropertyChangedFor(nameof(IsActivePeerPendingIncoming))]
    [NotifyPropertyChangedFor(nameof(IsActivePeerPendingOutgoing))]
    [NotifyPropertyChangedFor(nameof(StrangerBannerText))]
    public partial ContactRelationshipKind ActivePeerRelationship { get; set; } = ContactRelationshipKind.Friend;

    /// <summary>Pending friend request ID for the active 1-1 peer, if any.</summary>
    public Guid? ActivePeerPendingRequestId { get; private set; }

    /// <summary>True when the active room is an internal 1-1 direct chat with a non-friend colleague.</summary>
    public bool ShowStrangerBanner
        => this.HasSelectedRoom
           && this.IsDirectRoom
           && !this.IsOmnichannelRoom
           && this.ActivePeerRelationship != ContactRelationshipKind.Friend;

    /// <summary>True when the active stranger has no pending friend request.</summary>
    public bool IsActivePeerUnconnected => this.ActivePeerRelationship == ContactRelationshipKind.None;

    /// <summary>True when the active stranger sent us a pending friend request.</summary>
    public bool IsActivePeerPendingIncoming => this.ActivePeerRelationship == ContactRelationshipKind.PendingIncoming;

    /// <summary>True when we already sent a pending friend request to the active stranger.</summary>
    public bool IsActivePeerPendingOutgoing => this.ActivePeerRelationship == ContactRelationshipKind.PendingOutgoing;

    /// <summary>Localized banner message for the active 1-1 stranger conversation.</summary>
    public string StrangerBannerText
        => _strangerMessageBlocked
            ? _loc.StrangerMessageBlockedNotice
            : this.ActivePeerRelationship switch
            {
                ContactRelationshipKind.PendingIncoming => _loc.StrangerBannerIncomingRequest,
                ContactRelationshipKind.PendingOutgoing => _loc.StrangerBannerOutgoingRequest,
                ContactRelationshipKind.Friend or ContactRelationshipKind.None or _ => _loc.StrangerBannerNotInContacts,
            };

    /// <summary>Updates whether non-friend colleagues may send direct messages to the signed-in user.</summary>
    public Task<OpStatus> SetAllowStrangerMessagesPreferenceAsync(bool allowStrangerMessages, CancellationToken ct = default)
        => _session.SetStrangerMessagingPrivacyAsync(allowStrangerMessages, ct);

    /// <summary>Activates the <c>Strangers</c> filter pill in the Internal Chat sidebar.</summary>
    [RelayCommand]
    private async Task OpenStrangersFilterAsync()
    {
        this.ActiveSection = WorkspaceSection.InternalChat;
        this.ActiveFilter = ConversationFilterKind.All;
        this.IsStrangersFilterActive = true;
        this.RebuildFilterTabs();
        this.RefreshConversationList();

        if (this.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    /// <summary>Clears the <c>Strangers</c> filter pill and returns to the regular conversation list.</summary>
    [RelayCommand]
    private async Task ClearStrangersFilterAsync()
    {
        if (!this.IsStrangersFilterActive)
        {
            return;
        }

        this.IsStrangersFilterActive = false;
        this.RefreshConversationList();

        if (this.Conversations.Count > 0
            && (this.ActiveRoomId == Guid.Empty || this.FindConversationItem(this.ActiveRoomId) is null))
        {
            await this.SelectRoomAsync(this.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendStrangerFriendRequestAsync(CancellationToken ct)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Kind != ConversationKind.Direct || room.PeerMemberId == Guid.Empty)
        {
            return;
        }

        string greeting = _loc.Format("ContactsDefaultGreetingFormat", this.Account.DisplayName);
        await this.SendFriendRequestToPeerAsync(room.PeerMemberId, greeting, "chat", ct).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AcceptStrangerRequestAsync(CancellationToken ct)
    {
        if (this.ActivePeerPendingRequestId is not { } requestId)
        {
            return;
        }

        OpStatus status = await _session.RespondFriendRequestAsync(requestId, true, ct).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RejectStrangerRequestAsync(CancellationToken ct)
    {
        if (this.ActivePeerPendingRequestId is not { } requestId)
        {
            return;
        }

        OpStatus status = await _session.RespondFriendRequestAsync(requestId, false, ct).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CancelStrangerRequestAsync(CancellationToken ct)
    {
        if (this.ActivePeerPendingRequestId is not { } requestId)
        {
            return;
        }

        OpStatus status = await _session.CancelFriendRequestAsync(requestId, ct).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);
        }
    }

    private async Task SendFriendRequestToPeerAsync(
        Guid targetMemberId,
        string? greeting,
        string source,
        CancellationToken ct = default)
    {
        string effectiveGreeting = string.IsNullOrWhiteSpace(greeting)
            ? _loc.Format("ContactsDefaultGreetingFormat", this.Account.DisplayName)
            : greeting.Trim();

        (OpStatus status, _, _) = await _session
            .SendFriendRequestAsync(targetMemberId, effectiveGreeting, source, ct)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            await this.Contacts.RefreshAsync(ct).ConfigureAwait(true);
            this.RefreshDirectoryColleagues();
        }
    }

    private void OnContactsSnapshotApplied()
    {
        this.PendingContactsBadgeCount = this.Contacts.PendingTotalCount;
        this.SyncRoomStrangerFlags();
        this.RefreshConversationList();
        this.RefreshActivePeerRelationship();
        this.RefreshDirectoryColleagues();
    }

    private void SyncRoomStrangerFlags()
    {
        List<ConversationRoomItem> rooms = [.. _cache.Rooms];
        bool changed = false;
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem r = rooms[i];
            if (r.Section == WorkspaceSection.InternalChat
                && r.Kind == ConversationKind.Direct
                && r.PeerMemberId != Guid.Empty)
            {
                bool isStranger = !this.Contacts.IsFriend(r.PeerMemberId);
                if (r.IsStranger != isStranger)
                {
                    rooms[i] = r with { IsStranger = isStranger };
                    changed = true;
                }
            }
        }

        if (changed)
        {
            _cache.ReplaceMetadata(rooms, _cache.QuickReplies);
        }
    }

    private void RefreshActivePeerRelationship()
    {
        _strangerMessageBlocked = false;
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Kind != ConversationKind.Direct || room.Section != WorkspaceSection.InternalChat)
        {
            this.ActivePeerPendingRequestId = null;
            this.ActivePeerRelationship = ContactRelationshipKind.Friend;
            return;
        }

        (ContactRelationshipKind rel, Guid? reqId) = this.Contacts.GetRelationship(room.PeerMemberId);
        this.ActivePeerPendingRequestId = reqId;
        this.ActivePeerRelationship = rel;
        this.OnPropertyChanged(nameof(this.ShowStrangerBanner));
        this.OnPropertyChanged(nameof(this.StrangerBannerText));
    }

    private async Task OpenGroupFromContactsAsync(Guid roomId)
    {
        this.ActiveSection = WorkspaceSection.InternalChat;
        this.ActiveFilter = ConversationFilterKind.All;
        this.IsStrangersFilterActive = false;
        this.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(roomId).ConfigureAwait(true);
    }

    private async Task LeaveGroupFromContactsAsync(Guid roomId)
    {
        OpStatus status = await _session.LeaveRoomAsync(roomId).ConfigureAwait(true);
        if (status == OpStatus.Ok)
        {
            _cache.RemoveRoom(roomId);
            this.Contacts.RebuildViews();
            this.RefreshConversationList();
        }
    }

    private void OnSessionContactsChanged()
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _ = this.ReloadRoomsAndContactsFromPushAsync();
            }
        });

    private async Task ReloadRoomsAndContactsFromPushAsync()
    {
        IReadOnlyList<ConversationRoomItem> rooms = await _session.LoadRoomsAsync().ConfigureAwait(true);
        _cache.ReplaceMetadata(rooms, _cache.QuickReplies);
        await this.Contacts.RefreshAsync().ConfigureAwait(true);
    }
}
