// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Composer.Suggestions;

/// <summary>
/// Tracks the mentions picked from the composer popup and resolves, at send time, exactly which member ids and
/// <c>@all</c> flag belong on the outgoing message: only tokens still present in the final body count.
/// </summary>
internal sealed class ComposerMentionTracker
{
    /// <summary>Mirrors <c>SendMessage.MaxMentionIds</c> (the server's <c>ChatDomainPolicy.MaxMentionsPerMessage</c>); a send above it is refused, never truncated.</summary>
    internal const int MaxMentionsPerMessage = ComposerLimits.MaxMentions;

    private readonly List<(Guid MemberId, string Token)> _picked = [];
    private (string, IReadOnlyList<ConversationMemberItem>, int, Guid, bool, int)? _lastKey;
    private bool _lastLimitExceeded;

    /// <summary>Ids and the <c>@all</c> flag to send with a message.</summary>
    internal readonly record struct MentionResolution(IReadOnlyList<Guid> MemberIds, bool MentionAll);

    /// <summary>Records a member picked from the popup; <paramref name="token"/> is the exact inserted text (e.g. <c>@Name</c>).</summary>
    public void Pick(Guid memberId, string token)
    {
        if (memberId != Guid.Empty && !string.IsNullOrWhiteSpace(token))
        {
            _picked.Add((memberId, token.Trim()));
        }
    }

    /// <summary>Forgets every pick.</summary>
    public void Clear()
    {
        _picked.Clear();
        _lastKey = null;
    }

    /// <summary>
    /// Localized refusal notice when <paramref name="body"/> resolves to more than <see cref="MaxMentionsPerMessage"/> distinct members;
    /// <see cref="string.Empty"/> otherwise. The last result is memoized because <c>CanSendMessage</c> is read often. The key holds the roster reference and its count, so an in-place roster change with the same count is seen only once the body changes.
    /// </summary>
    internal string LimitText(string body, IReadOnlyList<ConversationMemberItem> members, Guid selfId, bool allowAll, LocalizationService loc)
    {
        if (string.IsNullOrEmpty(body) || !body.Contains('@', StringComparison.Ordinal))
        {
            return string.Empty;
        }

        (string, IReadOnlyList<ConversationMemberItem>, int, Guid, bool, int) key = (body, members, members.Count, selfId, allowAll, _picked.Count);
        if (_lastKey != key)
        {
            _lastKey = key;
            _lastLimitExceeded = this.Resolve(body, members, selfId, allowAll).MemberIds.Count > MaxMentionsPerMessage;
        }

        return _lastLimitExceeded ? loc.Format(nameof(LocalizationService.MentionLimitExceededFormat), MaxMentionsPerMessage) : string.Empty;
    }

    /// <summary>
    /// Resolves the ids and <c>@all</c> flag for <paramref name="body"/>. Every boundary-valid <c>@</c> consumes the
    /// longest candidate (picked token or typed display name), so a shorter stale pick never matches as a prefix.
    /// </summary>
    public MentionResolution Resolve(
        string body,
        IReadOnlyList<ConversationMemberItem> members,
        Guid selfId,
        bool allowAll)
    {
        List<Guid> ids = [];
        if (string.IsNullOrEmpty(body))
        {
            return new MentionResolution(ids, false);
        }

        body = body.Normalize(NormalizationForm.FormC);
        List<(string Name, Guid[] Ids)> candidates = new(members.Count + _picked.Count);
        for (int p = 0; p < _picked.Count; p++)
        {
            candidates.Add((_picked[p].Token.TrimStart('@').Normalize(NormalizationForm.FormC), [_picked[p].MemberId]));
        }

        for (int m = 0; m < members.Count; m++)
        {
            ConversationMemberItem member = members[m];
            if (member.MemberId == Guid.Empty || string.IsNullOrWhiteSpace(member.DisplayName))
            {
                continue;
            }

            string name = member.DisplayName.Trim().Normalize(NormalizationForm.FormC);
            candidates.Add((name, [member.MemberId]));
        }

        bool mentionAll = false;
        int i = 0;
        while (i < body.Length)
        {
            if (body[i] != '@' || !MentionSpanResolver.IsBoundaryBefore(body, i))
            {
                i++;
                continue;
            }

            int best = 0;
            bool bestPicked = false;
            List<Guid> bestIds = [];
            for (int c = 0; c < candidates.Count; c++)
            {
                string name = candidates[c].Name;
                bool picked = c < _picked.Count;
                if (name.Length == 0 || name.Length < best || body.Length - (i + 1) < name.Length)
                {
                    continue;
                }

                if (!body.AsSpan(i + 1, name.Length).Equals(name, StringComparison.OrdinalIgnoreCase)
                    || !MentionSpanResolver.IsBoundaryAfter(body, i + 1 + name.Length))
                {
                    continue;
                }

                if (name.Length > best || (picked && !bestPicked))
                {
                    best = name.Length;
                    bestPicked = picked;
                    bestIds = [];
                }

                if (name.Length == best && picked == bestPicked)
                {
                    bestIds.AddRange(candidates[c].Ids);
                }
            }

            if (best == 0)
            {
                if (allowAll && MentionSpanResolver.IsAllToken(body, i))
                {
                    mentionAll = true;
                    i += 4;
                    continue;
                }

                i++;
                continue;
            }

            // A picked token names its member; a typed name counts only when exactly one member carries it.
            IEnumerable<Guid> distinct = bestIds.Distinct();
            if (bestPicked || distinct.Count() == 1)
            {
                foreach (Guid id in distinct)
                {
                    if (id != selfId && !ids.Contains(id))
                    {
                        ids.Add(id);
                    }
                }
            }

            i += 1 + best;
        }

        return new MentionResolution(ids, mentionAll);
    }
}
