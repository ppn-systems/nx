// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Stateless sidebar filter, unread aggregation, room subtitle formatter, and member list builder.
/// </summary>
internal static class ConversationSidebarFilter
{
    public static List<FilterTabItemViewModel> BuildFilterTabs(
        WorkspaceSection section,
        ConversationFilterKind activeFilter,
        LocalizationService loc,
        Action<ConversationFilterKind> onSelected)
    {
        List<FilterTabItemViewModel> tabs = section == WorkspaceSection.InternalChat
            ?
            [
                new FilterTabItemViewModel(ConversationFilterKind.All, loc.Get("FilterAll"), onSelected),
                new FilterTabItemViewModel(ConversationFilterKind.Unread, loc.Get("FilterUnread"), onSelected),
                new FilterTabItemViewModel(ConversationFilterKind.Mentions, loc.Get("FilterMentions"), onSelected),
                new FilterTabItemViewModel(ConversationFilterKind.Channels, loc.Get("FilterChannels"), onSelected),
                new FilterTabItemViewModel(ConversationFilterKind.Direct, loc.Get("FilterDirect"), onSelected),
            ]
            :
            [
                new FilterTabItemViewModel(ConversationFilterKind.All, loc.Get("FilterAll"), onSelected),
                new FilterTabItemViewModel(ConversationFilterKind.Unread, loc.Get("FilterUnread"), onSelected),
                new FilterTabItemViewModel(ConversationFilterKind.Zalo, loc.Get("FilterZalo"), onSelected),
                new FilterTabItemViewModel(ConversationFilterKind.Messenger, loc.Get("FilterMessenger"), onSelected),
            ];

        for (int i = 0; i < tabs.Count; i++)
        {
            tabs[i].IsSelected = tabs[i].Kind == activeFilter;
        }

        return tabs;
    }

    public static WorkspaceUnreadSnapshot FilterRooms(
        IReadOnlyList<ConversationRoomItem> allRooms,
        WorkspaceSection activeSection,
        ConversationFilterKind activeFilter,
        string searchQuery,
        RoomDraftStore draftStore,
        DateTimeOffset nowUtc,
        LocalizationService loc,
        List<(ConversationRoomItem Room, string TimestampText, string DraftSnippet)> visibleRooms)
    {
        int internalUnread = 0;
        int omniUnread = 0;
        int priorityBadges = 0;
        bool plainUnread = false;

        for (int i = 0; i < allRooms.Count; i++)
        {
            ConversationRoomItem r = allRooms[i];
            if (r.Section == WorkspaceSection.InternalChat)
            {
                internalUnread += r.UnreadCount;
                priorityBadges += r.MentionCount + (r.Kind == ConversationKind.Direct ? r.UnreadCount : 0);
                if (r.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel && r.UnreadCount > 0)
                {
                    plainUnread = true;
                }
            }
            else
            {
                omniUnread += r.UnreadCount;
                priorityBadges += r.UnreadCount;
            }

            if (r.Section != activeSection
                || !MatchesFilter(r, activeFilter)
                || (!VietnameseTextFolder.ContainsFolded(r.Title, searchQuery)
                    && !VietnameseTextFolder.ContainsFolded(r.LastMessagePreview, searchQuery)))
            {
                continue;
            }

            string draftSnippet = draftStore.GetSnippet(r.RoomId);
            visibleRooms.Add((r, RelativeTimeFormatter.FormatShort(r.LastActivityAtUtc, nowUtc, loc), draftSnippet));
        }

        return new WorkspaceUnreadSnapshot(internalUnread, omniUnread, priorityBadges, plainUnread);
    }

    public static bool MatchesFilter(ConversationRoomItem room, ConversationFilterKind filter)
        => filter switch
        {
            ConversationFilterKind.All => true,
            ConversationFilterKind.Unread => room.UnreadCount > 0 || room.MentionCount > 0,
            ConversationFilterKind.Mentions => room.MentionCount > 0,
            ConversationFilterKind.Channels => room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel,
            ConversationFilterKind.Direct => room.Kind == ConversationKind.Direct,
            ConversationFilterKind.Zalo => room.ExternalChannel == ExternalChannelKind.ZaloPersonal,
            ConversationFilterKind.Messenger => room.ExternalChannel == ExternalChannelKind.FacebookMessenger,
            _ => true,
        };

    public static string FormatRoomSubtitle(ConversationRoomItem room, LocalizationService loc)
    {
        if (room.IsOverseeReadOnly)
        {
            return loc.Get("OverseeRoomSubtitle");
        }

        if (room.Kind == ConversationKind.Direct)
        {
            return room.IsOnline ? loc.Get("PresenceOnline") : loc.Get("PresenceOffline");
        }

        if (room.Section == WorkspaceSection.Omnichannel)
        {
            return room.Topic;
        }

        return string.IsNullOrWhiteSpace(room.Topic)
            ? loc.FormatMemberCount(room.MemberCount)
            : string.Create(CultureInfo.InvariantCulture, $"{loc.FormatMemberCount(room.MemberCount)} · {room.Topic}");
    }

    public static List<MemberListItemViewModel> BuildMemberViewModels(
        IReadOnlyList<ConversationMemberItem> members,
        Guid selfMemberId,
        bool showSelfOnlineStatus)
    {
        List<MemberListItemViewModel> list = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            ConversationMemberItem m = members[i];
            bool isOnline = m.MemberId == selfMemberId
                ? showSelfOnlineStatus && m.IsOnline
                : m.IsOnline;
            list.Add(new MemberListItemViewModel(
                m.MemberId,
                m.DisplayName,
                VietnameseTextFolder.ExtractInitials(m.DisplayName),
                m.AvatarColorIndex,
                m.RoleLabel,
                isOnline));
        }

        return list;
    }
}
