// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>Server switch of answering received friend requests. Showing them has no switch.</summary>
/// <param name="Enabled">Whether an agent may accept and decline (default on).</param>
public sealed record ChannelFriendAnswerSettings(bool Enabled)
{
    /// <summary>Environment variable that switches answering off.</summary>
    public const string EnabledVariable = "NX_CHANNEL_FRIEND_ANSWER_ENABLED";

    /// <summary>Gets the default: on.</summary>
    public static ChannelFriendAnswerSettings Default { get; } = new(true);

    /// <summary>Parses the raw environment value; unset or empty is on.</summary>
    /// <param name="enabled">Raw value of <see cref="EnabledVariable"/>.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="InvalidOperationException">The value is invalid; the message names the variable only.</exception>
    public static ChannelFriendAnswerSettings Parse(string? enabled)
    {
        if (string.IsNullOrWhiteSpace(enabled))
        {
            return Default;
        }

        string value = enabled.Trim();
        if (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1")
        {
            return Default;
        }

        return value.Equals("false", StringComparison.OrdinalIgnoreCase) || value == "0"
            ? new ChannelFriendAnswerSettings(false)
            : throw new InvalidOperationException($"Invalid {EnabledVariable}: must be true, false, 1 or 0.");
    }
}
