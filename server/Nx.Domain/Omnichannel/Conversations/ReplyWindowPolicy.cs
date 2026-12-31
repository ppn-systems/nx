// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Capabilities;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>Pure rules of the time in which a platform accepts a reply after the customer's last message.</summary>
public static class ReplyWindowPolicy
{
    /// <summary>
    /// Gets the instant from which a reply is refused: <see langword="null"/> when the platform has no window, and
    /// <see cref="DateTimeOffset.UnixEpoch"/> (long past) when it has one and the customer has not written yet.
    /// </summary>
    /// <param name="capabilities">What the conversation's channel can do.</param>
    /// <param name="lastInboundAt">Time of the customer's last message, or <see langword="null"/>.</param>
    /// <returns>The deadline, or <see langword="null"/>.</returns>
    public static DateTimeOffset? Deadline(ChannelCapabilities capabilities, DateTimeOffset? lastInboundAt)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        if (capabilities.ReplyWindow is not TimeSpan window)
        {
            return null;
        }

        return lastInboundAt is DateTimeOffset last ? last + window : DateTimeOffset.UnixEpoch;
    }

    /// <summary>Gets whether a reply to the customer is accepted at <paramref name="nowUtc"/>; the deadline itself is already closed.</summary>
    /// <param name="capabilities">What the conversation's channel can do.</param>
    /// <param name="lastInboundAt">Time of the customer's last message, or <see langword="null"/>.</param>
    /// <param name="nowUtc">Current time.</param>
    /// <returns><see langword="true"/> when the reply may be sent.</returns>
    public static bool AllowsReply(ChannelCapabilities capabilities, DateTimeOffset? lastInboundAt, DateTimeOffset nowUtc)
        => Deadline(capabilities, lastInboundAt) is not DateTimeOffset deadline || nowUtc < deadline;
}
