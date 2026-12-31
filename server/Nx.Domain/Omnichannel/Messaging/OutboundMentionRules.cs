// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>
/// Pure shape rules for the outbound mentions of one message. Whether the addressed people are known senders of the
/// conversation is a store question and is decided by the service, not here.
/// </summary>
public static class OutboundMentionRules
{
    /// <summary>Most mentions one message may carry.</summary>
    public const int MaxPerMessage = 20;

    /// <summary>Longest provider user identifier accepted in a mention.</summary>
    public const int MaxProviderUserIdLength = 64;

    private const int MinSpanLength = 2;

    /// <summary>Returns whether <paramref name="mentions"/> are a well-formed, non-overlapping set of <c>@name</c> spans over <paramref name="body"/>.</summary>
    /// <param name="body">The exact body that will be sent; offsets count UTF-16 chars of this text.</param>
    /// <param name="mentions">The mentions; at least one and at most <see cref="MaxPerMessage"/>.</param>
    /// <returns><see langword="true"/> when every mention is valid and no two spans overlap.</returns>
    public static bool IsWellFormed(string body, IReadOnlyList<ChannelMention> mentions)
    {
        if (body is null || mentions is null || mentions.Count < 1 || mentions.Count > MaxPerMessage)
        {
            return false;
        }

        ChannelMention[] sorted = new ChannelMention[mentions.Count];
        for (int i = 0; i < sorted.Length; i++)
        {
            ChannelMention? mention = mentions[i];
            if (mention is null || !IsWellFormedSpan(body, mention))
            {
                return false;
            }

            sorted[i] = mention;
        }

        Array.Sort(sorted, static (a, b) => a.Offset.CompareTo(b.Offset));
        for (int i = 1; i < sorted.Length; i++)
        {
            if ((long)sorted[i - 1].Offset + sorted[i - 1].Length > sorted[i].Offset)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsWellFormedSpan(string body, ChannelMention mention)
    {
        if (!IsWellFormedId(mention.ProviderUserId))
        {
            return false;
        }

        return mention.Offset >= 0
            && mention.Length >= MinSpanLength
            && (long)mention.Offset + mention.Length <= body.Length
            && body[mention.Offset] == '@';
    }

    private static bool IsWellFormedId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxProviderUserIdLength || string.Equals(id, "-1", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in id)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }
}
