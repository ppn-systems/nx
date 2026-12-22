// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel.Messages;
using Zalo.Net.Endpoints;

namespace Nx.Connector.Zalo.Outbound;

/// <summary>Maps the Nx <see cref="Reaction"/> contract to the closest <see cref="ZaloReactionType"/>.</summary>
internal static class ZaloReactionMap
{
    /// <summary>Maps a reaction; <see langword="null"/> for <see cref="Reaction.None"/> (Zalo.Net cannot remove a reaction) and unknown values.</summary>
    public static ZaloReactionType? TryMap(Reaction reaction)
        => reaction switch
        {
            Reaction.Like => ZaloReactionType.Like,
            Reaction.Heart => ZaloReactionType.Heart,
            Reaction.Haha => ZaloReactionType.Haha,
            Reaction.Wow => ZaloReactionType.Wow,
            Reaction.Cry => ZaloReactionType.Cry,
            Reaction.Angry => ZaloReactionType.Angry,
            Reaction.None => null,
            _ => null,
        };
}
