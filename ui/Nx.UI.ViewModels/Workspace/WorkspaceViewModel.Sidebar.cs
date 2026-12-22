// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Switches between Internal Chat, Omnichannel Inbox, Contacts, and Mobile Me sections.</summary>
    [RelayCommand]
    private async Task SwitchSectionAsync(WorkspaceSection section)
    {
        if (this.Navigation.ActiveSection == section)
        {
            if (this.Navigation.IsCompactLayout && section is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel)
            {
                this.BackToConversationList();
            }

            return;
        }

        this.Navigation.IsMobileDetailsOpen = false;
        this.IsMobileToolsOpen = false;
        this.IsMobileQuickRepliesOpen = false;
        this.IsMobileStickerOpen = false;
        this.Navigation.IsMobileConversationOpen = false;

        this.Navigation.ActiveSection = section;
        if (section == WorkspaceSection.PersonalMe)
        {
            return;
        }

        this.ActiveFilter = ConversationFilterKind.All;
        this.IsStrangersFilterActive = false;
        this.RebuildFilterTabs();
        this.RefreshConversationList();
        this.MessageSearch.SetQuery(this.SearchQuery);

        if (section == WorkspaceSection.Contacts)
        {
            await this.Contacts.RefreshAsync().ConfigureAwait(true);
            return;
        }

        if (this.Navigation.IsCompactLayout)
        {
            _suppressSelectionCallback = true;
            try
            {
                this.SelectedConversation = null;
            }
            finally
            {
                _suppressSelectionCallback = false;
            }

            return;
        }

        if (this.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    partial void OnSelectedConversationChanged(ConversationListItemViewModel? value)
    {
        if (_suppressSelectionCallback || value is null)
        {
            return;
        }

        if (value.RoomId == this.Room.ActiveRoomId)
        {
            if (this.Navigation.IsCompactLayout && !this.Navigation.IsMobileConversationOpen)
            {
                this.Navigation.IsMobileDetailsOpen = false;
                this.Navigation.IsMobileConversationOpen = true;
            }

            return;
        }

        Guid targetRoomId = value.RoomId;
        _dispatcher.Post(() =>
        {
            if (!_disposed && targetRoomId != this.Room.ActiveRoomId)
            {
                _ = this.SelectRoomFromUIAsync(targetRoomId);
            }
        });
    }

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        this.RefreshConversationList();
        this.MessageSearch.SetQuery(value);
    }

    /// <summary>Opens a row of the customer channels card; on compact layouts the chat replaces the details screen.</summary>
    private Task OpenCustomerChannelAsync(Guid roomId)
    {
        this.Navigation.IsMobileDetailsOpen = false;
        return this.SelectRoomFromUIAsync(roomId);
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
        => this.FilterTabs.ReplaceAll(ConversationSidebarFilter.BuildFilterTabs(this.ActiveFilter, _loc, this.SelectFilter));

    private void SelectFilter(ConversationFilterKind kind)
    {
        this.ActiveFilter = kind;
        this.IsStrangersFilterActive = false;
        foreach (FilterTabItemViewModel tab in this.FilterTabs)
        {
            tab.IsSelected = tab.Kind == kind;
        }

        this.RefreshConversationList();
    }

    private int? _contactsInputSignature;

    private void RefreshContactsIfInputsChanged(DateTimeOffset now)
    {
        int signature = ContactsInputSignature.Compute(_cache.Rooms, this.Labels.Items, now);
        if (_contactsInputSignature == signature)
        {
            return;
        }

        _contactsInputSignature = signature;
        this.Contacts.RebuildViews();
    }

    private void RefreshConversationList()
    {
        DateTimeOffset now = _time.GetUtcNow();
        List<(ConversationRoomItem Room, string TimestampText, string DraftSnippet)> visibleRooms = [];

        WorkspaceUnreadSnapshot unread = ConversationSidebarFilter.FilterRooms(
            _cache.Rooms,
            this.Navigation.ActiveSection,
            this.ActiveFilter,
            this.SearchQuery,
            _draftStore,
            now,
            _loc,
            visibleRooms,
            this.ActiveLabels.GetActiveFilterRoomSet(),
            this.ShowHiddenConversations,
            this.IsStrangersFilterActive);

        this.InternalUnreadTotal = unread.InternalUnreadTotal;
        this.OmnichannelUnreadTotal = unread.OmnichannelUnreadTotal;
        this.ScopePriorityBadgeCount = unread.ScopePriorityBadgeCount;
        this.ScopeHasPlainUnread = unread.ScopeHasPlainUnread;
        this.HasStrangerConversations = unread.StrangerRoomCount > 0;
        this.StrangersSummaryUnreadCount = unread.StrangerUnreadTotal;
        this.StrangersSummaryTimestampText = unread.LatestStrangerActivityAtUtc is { } latestStranger
            ? RelativeTimeFormatter.FormatShort(latestStranger, now, _loc)
            : string.Empty;
        this.ShowStrangersSummaryRow = this.Navigation.ActiveSection == WorkspaceSection.InternalChat
            && this.ActiveFilter == ConversationFilterKind.All
            && !this.IsStrangersFilterActive
            && string.IsNullOrWhiteSpace(this.SearchQuery)
            && !this.ActiveLabels.HasActiveFilter
            && unread.StrangerRoomCount > 0;
        this.RefreshContactsIfInputsChanged(now);

        Dictionary<Guid, ConversationListItemViewModel> existing = new(this.Conversations.Count);
        for (int i = 0; i < this.Conversations.Count; i++)
        {
            existing[this.Conversations[i].RoomId] = this.Conversations[i];
        }

        Dictionary<Guid, int>? internalLabelColors = null;
        Dictionary<Guid, int>? omnichannelLabelColors = null;
        List<ConversationListItemViewModel> items = new(visibleRooms.Count);
        for (int i = 0; i < visibleRooms.Count; i++)
        {
            (ConversationRoomItem r, string timestampText, string draftSnippet) = visibleRooms[i];
            Dictionary<Guid, int> labelColors = r.Section == WorkspaceSection.Omnichannel
                ? omnichannelLabelColors ??= this.OmnichannelLabels.BuildPrimaryLabelColorIndex()
                : internalLabelColors ??= this.Labels.BuildPrimaryLabelColorIndex();
            bool hasLabel = labelColors.TryGetValue(r.RoomId, out int labelColor);
            string unitBadge = UnitBadgeFormatter.Format(r.ManagedUnitKind, _loc);
            if (existing.TryGetValue(r.RoomId, out ConversationListItemViewModel? reused)
                && reused.HasSameImmutableShape(r, unitBadge))
            {
                reused.UpdateInPlace(
                    timestampText,
                    r.LastMessageSenderPrefix,
                    r.LastMessagePreview,
                    draftSnippet,
                    r.UnreadCount,
                    r.MentionCount,
                    r.RoomId == this.Room.ActiveRoomId,
                    hasLabel,
                    labelColor,
                    RoomMuteState.IsActive(r, now),
                    r.IsMarkedUnread);
                items.Add(reused);
                continue;
            }

            ConversationListItemViewModel item = new(
                r.RoomId,
                r.Kind,
                r.ExternalChannel,
                r.Title,
                VietnameseTextFolder.ExtractInitials(r.Title),
                r.AvatarColorIndex,
                r.IsOnline,
                r.IsPinned,
                r.IsOverseeReadOnly,
                timestampText,
                r.LastMessageSenderPrefix,
                r.LastMessagePreview,
                draftSnippet,
                r.UnreadCount,
                r.MentionCount)
            {
                IsSelected = r.RoomId == this.Room.ActiveRoomId,
                HasPrimaryLabel = hasLabel,
                PrimaryLabelColorIndex = labelColor,
                AvatarObjectId = r.AvatarObjectId,
                UnitBadgeText = unitBadge,
                IsGroup = r.IsGroup,
                IsMuted = RoomMuteState.IsActive(r, now),
                IsMarkedUnread = r.IsMarkedUnread,
                OffersMarkers = ThreadMarkerPolicy.Offers(r),
            };
            if (r.AvatarObjectId != Guid.Empty)
            {
                item.AvatarBytes = this.TryGetAvatar(r.AvatarObjectId);
                if (item.AvatarBytes is null)
                {
                    this.RequestAvatar(r.AvatarObjectId, bytes => item.AvatarBytes = bytes);
                }
            }

            items.Add(item);
        }

        _suppressSelectionCallback = true;
        try
        {
            this.Conversations.SynchronizeTo(items);
            ConversationListItemViewModel? active = this.FindConversationItem(this.Room.ActiveRoomId);
            if (!ReferenceEquals(this.SelectedConversation, active))
            {
                this.SelectedConversation = active;
            }
        }
        finally
        {
            _suppressSelectionCallback = false;
        }

        this.CustomerInfo.CustomerChannels.Refresh();
        _onBadgeCountsChanged?.Invoke();
        _muteCoordinator.Rearm();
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
    /// <summary>Localized refusal notice while the composer text resolves to more distinct mentions than one message may carry; empty otherwise.</summary>
    public string MentionLimitText => _mentions.LimitText(this.ComposerText, _cache.ActiveMembers, this.Account.MemberId, this.Room.IsGroupOrChannel && !this.Room.IsOmnichannelRoom, _loc);
}
