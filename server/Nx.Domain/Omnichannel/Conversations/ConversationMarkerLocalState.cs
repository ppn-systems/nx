// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>The Nx-side marker values of one conversation as read before a provider pull, with which kinds still have an undelivered local intent.</summary>
public sealed record ConversationMarkerLocalState
{
    /// <summary>Gets the conversation identifier.</summary>
    public required Guid ConversationId { get; init; }

    /// <summary>Gets the provider thread id (bare); never printed.</summary>
    public required string ProviderThreadId { get; init; }

    /// <summary>Gets whether the conversation is direct or a group.</summary>
    public required ChannelConversationKind ConversationKind { get; init; }

    /// <summary>Gets whether the conversation is pinned in Nx.</summary>
    public bool Pinned { get; init; }

    /// <summary>Gets the end of the local mute (UTC), or <see langword="null"/> when never muted.</summary>
    public DateTimeOffset? MutedUntil { get; init; }

    /// <summary>Gets whether the conversation is manually marked unread in Nx.</summary>
    public bool ManualUnread { get; init; }

    /// <summary>Gets when the marker row was last written, or <see langword="null"/> when no marker row exists yet.</summary>
    public DateTimeOffset? UpdatedAt { get; init; }

    /// <summary>Gets whether a pin push is still pending.</summary>
    public bool PinPending { get; init; }

    /// <summary>Gets whether a mute push is still pending.</summary>
    public bool MutePending { get; init; }

    /// <summary>Gets whether a manual-unread push is still pending.</summary>
    public bool ManualUnreadPending { get; init; }

    /// <summary>Returns the conversation id only; never the provider thread id.</summary>
    /// <returns>A short description.</returns>
    public override string ToString() => $"ConversationMarkerLocalState {{ ConversationId = {this.ConversationId} }}";
}
