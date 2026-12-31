// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>
/// Stateless sidebar filter, unread aggregation, room subtitle formatter, and member list builder.
/// </summary>
internal static class ConversationSidebarFilter
{
    public static List<FilterTabItemViewModel> BuildFilterTabs(
        ConversationFilterKind activeFilter,
        LocalizationService loc,
        Action<ConversationFilterKind> onSelected,
        InboxFilterViewModel inbox)
    {
        List<FilterTabItemViewModel> tabs =
        [
            new FilterTabItemViewModel(ConversationFilterKind.All, loc.Get("FilterAll"), onSelected),
            new FilterTabItemViewModel(ConversationFilterKind.Unread, loc.Get("FilterUnread"), onSelected),
        ];

        if (inbox.IsOffered)
        {
            tabs.Add(new FilterTabItemViewModel(ConversationFilterKind.NotAnswered, loc.Get("InboxFilterNotAnswered"), onSelected));
        }

        for (int i = 0; i < tabs.Count; i++)
        {
            tabs[i].CountText = inbox.IsOffered ? inbox.TabCount(tabs[i].Kind) : string.Empty;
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
        List<(ConversationRoomItem Room, string TimestampText, string DraftSnippet)> visibleRooms,
        FoldedTextCache folded,
        IReadOnlySet<Guid>? labelFilteredRoomIds = null,
        bool showHidden = false,
        bool strangersOnly = false)
    {
        int internalUnread = 0;
        int omniUnread = 0;
        int priorityBadges = 0;
        int strangerRoomCount = 0;
        int strangerUnreadTotal = 0;
        DateTimeOffset? latestStrangerActivity = null;
        string foldedQuery = VietnameseTextFolder.Fold(searchQuery);
        bool hasQueryOrLabelFilter = !string.IsNullOrWhiteSpace(searchQuery) || labelFilteredRoomIds is not null;

        for (int i = 0; i < allRooms.Count; i++)
        {
            ConversationRoomItem r = allRooms[i];
            if (r.Section == WorkspaceSection.InternalChat)
            {
                bool silenced = RoomNotifyLevelDefaults.Resolve(r.Kind, r.NotifyLevel) == NotifyLevel.None;
                internalUnread += silenced ? 0 : r.UnreadCount;
                priorityBadges += r.MentionCount + (r.Kind == ConversationKind.Direct && !silenced ? r.UnreadCount : 0);
                if (r.Kind == ConversationKind.Direct && r.IsStranger && (!r.IsHidden || showHidden))
                {
                    strangerRoomCount++;
                    strangerUnreadTotal += r.UnreadCount;
                    if (latestStrangerActivity is null || r.LastActivityAtUtc > latestStrangerActivity.Value)
                    {
                        latestStrangerActivity = r.LastActivityAtUtc;
                    }
                }
            }
            else
            {
                if (!RoomMuteState.IsActive(r, nowUtc))
                {
                    omniUnread += r.UnreadCount;
                    priorityBadges += r.UnreadCount;
                }
            }

            if (r.Section != activeSection
                || (r.IsHidden && !showHidden && string.IsNullOrWhiteSpace(searchQuery))
                || !MatchesFilter(r, activeFilter)
                || (labelFilteredRoomIds is not null && !labelFilteredRoomIds.Contains(r.RoomId))
                || (!folded.ContainsPrefolded(r.Title, foldedQuery)
                    && !folded.ContainsPrefolded(r.LastMessagePreview, foldedQuery)))
            {
                continue;
            }

            if (activeSection == WorkspaceSection.InternalChat)
            {
                if (strangersOnly)
                {
                    if (r.Kind != ConversationKind.Direct || !r.IsStranger)
                    {
                        continue;
                    }
                }
                else if (r.Kind == ConversationKind.Direct && r.IsStranger && !hasQueryOrLabelFilter)
                {
                    continue;
                }
            }

            string draftSnippet = draftStore.GetSnippet(r.RoomId);
            visibleRooms.Add((r, RelativeTimeFormatter.FormatShort(r.LastActivityAtUtc, nowUtc, loc), draftSnippet));
        }

        // Overseen rooms follow the member's own: their pages are loaded from the foot of the list.
        visibleRooms.Sort(static (a, b) =>
        {
            int pinCmp = b.Room.IsPinned.CompareTo(a.Room.IsPinned);
            if (pinCmp != 0)
            {
                return pinCmp;
            }

            int overseenCmp = a.Room.IsOverseeReadOnly.CompareTo(b.Room.IsOverseeReadOnly);
            return overseenCmp != 0 ? overseenCmp : b.Room.LastActivityAtUtc.CompareTo(a.Room.LastActivityAtUtc);
        });

        return new WorkspaceUnreadSnapshot(
            internalUnread,
            omniUnread,
            priorityBadges,
            strangerRoomCount,
            strangerUnreadTotal,
            latestStrangerActivity);
    }

    public static bool MatchesFilter(ConversationRoomItem room, ConversationFilterKind filter)
        => filter switch
        {
            ConversationFilterKind.All => true,
            ConversationFilterKind.Unread => room.UnreadCount > 0 || room.MentionCount > 0 || room.IsMarkedUnread,
            ConversationFilterKind.NotAnswered => true,
            _ => true,
        };

    public static string FormatRoomSubtitle(ConversationRoomItem room, LocalizationService loc)
    {
        if (room.IsOverseeReadOnly)
        {
            return loc.Get("OverseeRoomSubtitle");
        }

        if (room.IsGroup)
        {
            return room.GroupMemberCount > 0 ? loc.FormatMemberCount(room.GroupMemberCount) : loc.Get("GroupConversationFallbackTitle");
        }

        if (room.Kind == ConversationKind.Direct)
        {
            return string.Empty;
        }

        if (room.Section == WorkspaceSection.Omnichannel)
        {
            return room.Topic;
        }

        return string.IsNullOrWhiteSpace(room.Topic)
            ? loc.FormatMemberCount(room.MemberCount)
            : string.Create(CultureInfo.InvariantCulture, $"{loc.FormatMemberCount(room.MemberCount)} · {room.Topic}");
    }
}
