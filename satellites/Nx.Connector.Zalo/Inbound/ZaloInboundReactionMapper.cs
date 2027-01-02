// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Zalo.Net.Contracts;
using Zalo.Net.Endpoints;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>Maps realtime <see cref="ZaloReactionEvent"/> frames into <see cref="IChannelMessageStateStore"/> updates.</summary>
internal sealed class ZaloInboundReactionMapper
{
    private readonly IChannelMessageStateStore _states;

    public ZaloInboundReactionMapper(IChannelMessageStateStore states)
    {
        ArgumentNullException.ThrowIfNull(states);
        _states = states;
    }

    /// <summary>Maps a Zalo reaction event to <see cref="Reaction"/>.</summary>
    public static Reaction MapReaction(ZaloReactionEvent reaction)
    {
        ArgumentNullException.ThrowIfNull(reaction);
        if (string.IsNullOrWhiteSpace(reaction.ReactionIcon) && reaction.ReactionType < 0)
        {
            return Reaction.None;
        }

        return reaction.ReactionType switch
        {
            (int)ZaloReactionType.Like => Reaction.Like,
            (int)ZaloReactionType.Heart or (int)ZaloReactionType.Love => Reaction.Heart,
            (int)ZaloReactionType.Haha or (int)ZaloReactionType.TearsOfJoy => Reaction.Haha,
            (int)ZaloReactionType.Wow => Reaction.Wow,
            (int)ZaloReactionType.Cry or (int)ZaloReactionType.BrokenHeart => Reaction.Cry,
            (int)ZaloReactionType.Angry or (int)ZaloReactionType.Dislike => Reaction.Angry,
            _ => reaction.ReactionIcon switch
            {
                "/-strong" => Reaction.Like,
                "/-heart" => Reaction.Heart,
                ":>" => Reaction.Haha,
                ":o" => Reaction.Wow,
                ":-((" => Reaction.Cry,
                ":-h" => Reaction.Angry,
                "" => Reaction.None,
                _ => Reaction.Like,
            },
        };
    }

    /// <summary>Applies a realtime reaction event onto the stored message when present.</summary>
    public async Task ApplyAsync(OrganizationId organizationId, Guid channelAccountId, ZaloReactionEvent reaction, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reaction);
        string targetId = !string.IsNullOrEmpty(reaction.TargetGlobalMsgId)
            ? reaction.TargetGlobalMsgId
            : reaction.TargetCliMsgId;
        if (string.IsNullOrEmpty(reaction.ThreadId) || string.IsNullOrEmpty(targetId))
        {
            return;
        }

        Reaction mapped = MapReaction(reaction);
        _ = await _states
            .SetReactionByProviderIdAsync(organizationId, channelAccountId, reaction.ThreadId, targetId, mapped, !reaction.IsSelf, ct)
            .ConfigureAwait(false);
    }
}
