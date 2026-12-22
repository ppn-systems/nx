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

    /// <summary>Updates whether non-friend colleagues may send direct messages to the signed-in user.</summary>
    public Task<OpStatus> SetAllowStrangerMessagesPreferenceAsync(bool allowStrangerMessages, CancellationToken ct = default)
        => _session.SetStrangerMessagingPrivacyAsync(allowStrangerMessages, ct);

    /// <summary>Activates the <c>Strangers</c> filter pill in the Internal Chat sidebar.</summary>
    [RelayCommand]
    private async Task OpenStrangersFilterAsync()
    {
        this.Navigation.ActiveSection = WorkspaceSection.InternalChat;
        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.IsStrangersFilterActive = true;
        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();

        if (this.ConversationList.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    /// <summary>Clears the <c>Strangers</c> filter pill and returns to the regular conversation list.</summary>
    [RelayCommand]
    private async Task ClearStrangersFilterAsync()
    {
        if (!this.ConversationList.IsStrangersFilterActive)
        {
            return;
        }

        this.ConversationList.IsStrangersFilterActive = false;
        this.RefreshConversationList();

        if (this.ConversationList.Conversations.Count > 0
            && (this.Room.ActiveRoomId == Guid.Empty || this.ConversationList.FindConversationItem(this.Room.ActiveRoomId) is null))
        {
            await this.SelectRoomAsync(this.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    private void OnContactsSnapshotApplied()
    {
        this.PendingContactsBadgeCount = this.Contacts.PendingTotalCount;
        this.SyncRoomStrangerFlags();
        this.ConversationList.MarkContactsInputsApplied();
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
        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.IsStrangersFilterActive = false;
        this.ConversationList.RebuildFilterTabs();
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
