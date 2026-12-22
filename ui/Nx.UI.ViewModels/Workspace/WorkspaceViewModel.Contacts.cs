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

    /// <summary>Updates whether non-friend colleagues may send direct messages to the signed-in user.</summary>
    public Task<OpStatus> SetAllowStrangerMessagesPreferenceAsync(bool allowStrangerMessages, CancellationToken ct = default)
        => _session.SetStrangerMessagingPrivacyAsync(allowStrangerMessages, ct);

    /// <summary>Activates the <c>Strangers</c> filter pill in the Internal Chat sidebar.</summary>
    [RelayCommand]
    private async Task OpenStrangersFilterAsync()
    {
        this.Navigation.ActiveSection = WorkspaceSection.InternalChat;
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
            && (this.Room.ActiveRoomId == Guid.Empty || this.FindConversationItem(this.Room.ActiveRoomId) is null))
        {
            await this.SelectRoomAsync(this.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    private void OnContactsSnapshotApplied()
    {
        this.PendingContactsBadgeCount = this.Contacts.PendingTotalCount;
        this.SyncRoomStrangerFlags();
        _contactsInputSignature = ContactsInputSignature.Compute(_cache.Rooms, this.Labels.Items, _time.GetUtcNow());
        this.RefreshConversationList();
        this.Room.RefreshActivePeerRelationship();
        this.NewDirectChatModal.Refresh();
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

    private async Task OpenGroupFromContactsAsync(Guid roomId)
    {
        this.Navigation.ActiveSection = WorkspaceSection.InternalChat;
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
