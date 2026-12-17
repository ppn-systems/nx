// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Switches between Internal Chat and Omnichannel Inbox sections.</summary>
    [RelayCommand]
    private async Task SwitchSectionAsync(WorkspaceSection section)
    {
        if (this.ActiveSection == section)
        {
            return;
        }

        this.ActiveSection = section;
        this.ActiveFilter = ConversationFilterKind.All;
        this.RebuildFilterTabs();
        this.RefreshConversationList();

        if (this.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    /// <summary>Selects a conversation by its sidebar item.</summary>
    [RelayCommand]
    private Task SelectConversationAsync(ConversationListItemViewModel? item)
        => item is null ? Task.CompletedTask : this.SelectRoomAsync(item.RoomId);

    partial void OnSelectedConversationChanged(ConversationListItemViewModel? value)
    {
        if (_suppressSelectionCallback || value is null || value.RoomId == this.ActiveRoomId)
        {
            return;
        }

        Guid targetRoomId = value.RoomId;
        _dispatcher.Post(() =>
        {
            if (!_disposed && targetRoomId != this.ActiveRoomId)
            {
                _ = this.SelectRoomFromUIAsync(targetRoomId);
            }
        });
    }

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        this.RefreshConversationList();
    }

    private async Task SelectRoomFromUIAsync(Guid roomId)
    {
        try
        {
            await this.SelectRoomAsync(roomId).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation during room teardown.
        }
    }

    private void RebuildFilterTabs()
        => this.FilterTabs.ReplaceAll(ConversationSidebarFilter.BuildFilterTabs(
            this.ActiveSection,
            this.ActiveFilter,
            _loc,
            this.SelectFilter));

    private void SelectFilter(ConversationFilterKind kind)
    {
        this.ActiveFilter = kind;
        foreach (FilterTabItemViewModel tab in this.FilterTabs)
        {
            tab.IsSelected = tab.Kind == kind;
        }

        this.RefreshConversationList();
    }

    private void RefreshConversationList()
    {
        DateTimeOffset now = _time.GetUtcNow();
        List<(ConversationRoomItem Room, string TimestampText, string DraftSnippet)> visibleRooms = [];

        WorkspaceUnreadSnapshot unread = ConversationSidebarFilter.FilterRooms(
            _cache.Rooms,
            this.ActiveSection,
            this.ActiveFilter,
            this.SearchQuery,
            _draftStore,
            now,
            _loc,
            visibleRooms);

        this.InternalUnreadTotal = unread.InternalUnreadTotal;
        this.OmnichannelUnreadTotal = unread.OmnichannelUnreadTotal;
        this.ScopePriorityBadgeCount = unread.ScopePriorityBadgeCount;
        this.ScopeHasPlainUnread = unread.ScopeHasPlainUnread;

        bool sameSequence = this.Conversations.Count == visibleRooms.Count;
        if (sameSequence)
        {
            for (int i = 0; i < visibleRooms.Count; i++)
            {
                if (this.Conversations[i].RoomId != visibleRooms[i].Room.RoomId)
                {
                    sameSequence = false;
                    break;
                }
            }
        }

        if (sameSequence)
        {
            for (int i = 0; i < visibleRooms.Count; i++)
            {
                (ConversationRoomItem r, string timestampText, string draftSnippet) = visibleRooms[i];
                this.Conversations[i].UpdateInPlace(
                    timestampText,
                    r.LastMessageSenderPrefix,
                    r.LastMessagePreview,
                    draftSnippet,
                    r.UnreadCount,
                    r.MentionCount,
                    r.RoomId == this.ActiveRoomId);
            }
        }
        else
        {
            List<ConversationListItemViewModel> items = new(visibleRooms.Count);
            for (int i = 0; i < visibleRooms.Count; i++)
            {
                (ConversationRoomItem r, string timestampText, string draftSnippet) = visibleRooms[i];
                items.Add(new ConversationListItemViewModel(
                    r.RoomId,
                    r.Section,
                    r.Kind,
                    r.ExternalChannel,
                    r.Title,
                    VietnameseTextFolder.ExtractInitials(r.Title),
                    r.AvatarColorIndex,
                    r.IsOnline,
                    r.IsPinned,
                    r.IsMuted,
                    r.IsOverseeReadOnly,
                    timestampText,
                    r.LastMessageSenderPrefix,
                    r.LastMessagePreview,
                    draftSnippet,
                    r.UnreadCount,
                    r.MentionCount)
                {
                    IsSelected = r.RoomId == this.ActiveRoomId,
                });
            }

            _suppressSelectionCallback = true;
            try
            {
                this.Conversations.ReplaceAll(items);
                this.SelectedConversation = this.FindConversationItem(this.ActiveRoomId);
            }
            finally
            {
                _suppressSelectionCallback = false;
            }
        }

        _onBadgeCountsChanged?.Invoke();
    }

    private ConversationListItemViewModel? FindConversationItem(Guid roomId)
    {
        for (int i = 0; i < this.Conversations.Count; i++)
        {
            if (this.Conversations[i].RoomId == roomId)
            {
                return this.Conversations[i];
            }
        }

        return null;
    }
}
