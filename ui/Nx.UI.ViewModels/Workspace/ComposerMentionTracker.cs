// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Timeline;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Tracks the mentions picked from the composer popup and resolves, at send time, exactly which member ids and
/// <c>@all</c> flag belong on the outgoing message: only tokens still present in the final body count.
/// </summary>
internal sealed class ComposerMentionTracker
{
    /// <summary>Mirrors the server's <c>ChatDomainPolicy.MaxMentionsPerMessage</c>; the server stays authoritative.</summary>
    internal const int MaxMentionsPerMessage = 50;

    private readonly List<(Guid MemberId, string Token)> _picked = [];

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
    public void Clear() => _picked.Clear();

    /// <summary>Resolves the ids and <c>@all</c> flag for <paramref name="body"/>.</summary>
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

        // (a) picked ids whose exact token is still in the body.
        for (int p = 0; p < _picked.Count; p++)
        {
            (Guid memberId, string token) = _picked[p];
            if (memberId != selfId && !ids.Contains(memberId) && ContainsToken(body, token))
            {
                ids.Add(memberId);
            }
        }

        // (b) typed full display names that identify exactly one member.
        List<string> names = new(members.Count);
        for (int m = 0; m < members.Count; m++)
        {
            if (members[m].MemberId != Guid.Empty && !string.IsNullOrWhiteSpace(members[m].DisplayName))
            {
                names.Add(members[m].DisplayName.Trim());
            }
        }

        bool mentionAll = false;
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] != '@')
            {
                continue;
            }

            if (allowAll && MentionSpanResolver.IsAllToken(body, i))
            {
                mentionAll = true;
            }

            int len = MentionSpanResolver.MatchNameLength(body, i, names);
            if (len == 0)
            {
                continue;
            }

            Guid only = Guid.Empty;
            int matches = 0;
            for (int m = 0; m < members.Count; m++)
            {
                ConversationMemberItem member = members[m];
                if (member.MemberId != Guid.Empty
                    && string.Equals(member.DisplayName?.Trim(), body[(i + 1)..(i + 1 + len)], StringComparison.OrdinalIgnoreCase))
                {
                    only = member.MemberId;
                    matches++;
                }
            }

            if (matches == 1 && only != selfId && !ids.Contains(only))
            {
                ids.Add(only);
            }
        }

        if (ids.Count > MaxMentionsPerMessage)
        {
            ids.RemoveRange(MaxMentionsPerMessage, ids.Count - MaxMentionsPerMessage);
        }

        return new MentionResolution(ids, mentionAll);
    }

    private static bool ContainsToken(string body, string token)
    {
        int from = 0;
        while (from <= body.Length - token.Length)
        {
            int idx = body.IndexOf(token, from, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return false;
            }

            if (MentionSpanResolver.IsBoundaryBefore(body, idx) && MentionSpanResolver.IsBoundaryAfter(body, idx + token.Length))
            {
                return true;
            }

            from = idx + 1;
        }

        return false;
    }
}
