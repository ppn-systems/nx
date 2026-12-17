// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Stateless autocomplete matcher for <c>@</c> mentions and <c>/</c> omnichannel quick replies.
/// </summary>
internal static class ComposerAutocompleteEngine
{
    public static List<ComposerSuggestionItemViewModel> BuildSuggestions(
        string? text,
        bool isOmnichannelRoom,
        bool enableQuickReplySuggestions,
        bool enableMentionSuggestions,
        IReadOnlyList<QuickReplyTemplate> quickReplies,
        IReadOnlyList<ConversationMemberItem> activeMembers)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        if (enableQuickReplySuggestions && isOmnichannelRoom && text.StartsWith('/'))
        {
            string filter = text.Trim();
            List<ComposerSuggestionItemViewModel> matches = [];
            for (int i = 0; i < quickReplies.Count; i++)
            {
                QuickReplyTemplate t = quickReplies[i];
                if (VietnameseTextFolder.ContainsFolded(t.Shortcut, filter)
                    || VietnameseTextFolder.ContainsFolded(t.Title, filter))
                {
                    matches.Add(new ComposerSuggestionItemViewModel(
                        ComposerSuggestionKind.QuickReply,
                        t.Shortcut,
                        t.Title,
                        t.Content,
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
                List<ComposerSuggestionItemViewModel> mentionMatches = [];
                for (int i = 0; i < activeMembers.Count; i++)
                {
                    ConversationMemberItem m = activeMembers[i];
                    if (VietnameseTextFolder.ContainsFolded(m.DisplayName, query))
                    {
                        mentionMatches.Add(new ComposerSuggestionItemViewModel(
                            ComposerSuggestionKind.Mention,
                            "@",
                            m.DisplayName,
                            m.RoleLabel,
                            "@" + m.DisplayName,
                            m.MemberId));
                    }
                }

                return mentionMatches;
            }
        }

        return [];
    }
}
