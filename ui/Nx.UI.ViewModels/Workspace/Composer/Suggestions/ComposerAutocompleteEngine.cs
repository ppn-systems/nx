// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Composer.Suggestions;

/// <summary>
/// Stateless autocomplete matcher for <c>@</c> mentions and <c>/</c> omnichannel quick replies.
/// </summary>
internal static class ComposerAutocompleteEngine
{
    private const int MaxMentionSuggestions = 8;

    public static List<ComposerSuggestionItemViewModel> BuildSuggestions(
        string? text,
        bool isOmnichannelRoom,
        bool enableQuickReplySuggestions,
        bool enableMentionSuggestions,
        IReadOnlyList<QuickReplyTemplate> quickReplies,
        IReadOnlyList<ConversationMemberItem> activeMembers,
        LocalizationService loc,
        Guid selfId = default,
        bool allowMentionAll = false,
        Func<string, string>? previewQuickReply = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        if (enableQuickReplySuggestions && isOmnichannelRoom && text.StartsWith('/'))
        {
            string filter = text.Trim();
            FoldedQuery foldedFilter = FoldedQuery.Create(filter);
            List<ComposerSuggestionItemViewModel> matches = [];
            for (int i = 0; i < quickReplies.Count; i++)
            {
                QuickReplyTemplate t = quickReplies[i];
                if (foldedFilter.Matches(t.Shortcut)
                    || foldedFilter.Matches(t.Title))
                {
                    matches.Add(new ComposerSuggestionItemViewModel(
                        ComposerSuggestionKind.QuickReply,
                        t.Shortcut,
                        t.Title,
                        previewQuickReply?.Invoke(t.Content) ?? t.Content,
                        t.Content));
                }
            }

            return matches;
        }

        int atIdx = enableMentionSuggestions ? text.LastIndexOf('@') : -1;
        if (atIdx >= 0 && (atIdx == 0 || char.IsWhiteSpace(text[atIdx - 1])))
        {
            string query = text[(atIdx + 1)..];
            if (!query.Contains('\n', StringComparison.Ordinal))
            {
                return BuildMentionSuggestions(query, activeMembers, selfId, allowMentionAll, loc);
            }
        }

        return [];
    }

    private static List<ComposerSuggestionItemViewModel> BuildMentionSuggestions(
        string query,
        IReadOnlyList<ConversationMemberItem> members,
        Guid selfId,
        bool allowMentionAll,
        LocalizationService loc)
    {
        string foldedQuery = VietnameseTextFolder.Fold(query);
        string wordQuery = " " + foldedQuery;
        List<(int Rank, string Folded, ConversationMemberItem Member)> hits = [];
        for (int i = 0; i < members.Count; i++)
        {
            ConversationMemberItem m = members[i];
            if (m.MemberId == Guid.Empty || m.MemberId == selfId)
            {
                continue;
            }

            string folded = VietnameseTextFolder.Fold(m.DisplayName);
            if (folded.StartsWith(foldedQuery, StringComparison.Ordinal))
            {
                hits.Add((0, folded, m));
            }
            else if (folded.Contains(wordQuery, StringComparison.Ordinal))
            {
                hits.Add((1, folded, m));
            }
        }

        hits.Sort(static (a, b) => a.Rank != b.Rank
            ? a.Rank.CompareTo(b.Rank)
            : string.CompareOrdinal(a.Folded, b.Folded));

        List<ComposerSuggestionItemViewModel> result = new(MaxMentionSuggestions);
        if (allowMentionAll && "all".StartsWith(foldedQuery, StringComparison.Ordinal))
        {
            result.Add(new ComposerSuggestionItemViewModel(
                ComposerSuggestionKind.MentionAll, "@", "@all", loc.Get("ComposerMentionAllHint"), "@all", null));
        }

        for (int i = 0; i < hits.Count && result.Count < MaxMentionSuggestions; i++)
        {
            ConversationMemberItem m = hits[i].Member;
            result.Add(new ComposerSuggestionItemViewModel(
                ComposerSuggestionKind.Mention, "@", m.DisplayName, MemberSecondLine.Of(m, loc), "@" + m.DisplayName, m.MemberId));
        }

        return result;
    }
}
