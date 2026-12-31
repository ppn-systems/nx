// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Omnichannel.Messaging;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Outbound;

/// <summary>
/// Maps stored outbound mentions to Zalo.Net mentions. Offsets and lengths are UTF-16 chars on both sides, so they pass through
/// verbatim. This is the single place in <c>satellites/</c> that builds a Zalo mention.
/// </summary>
internal static class ZaloMentionMap
{
    public static IReadOnlyList<ZaloMention> From(IReadOnlyList<ChannelMention> mentions)
    {
        ArgumentNullException.ThrowIfNull(mentions);
        List<ZaloMention> mapped = new(mentions.Count);
        foreach (ChannelMention mention in mentions)
        {
            mapped.Add(new ZaloMention(mention.ProviderUserId, mention.Offset, mention.Length, false));
        }

        return mapped;
    }
}
