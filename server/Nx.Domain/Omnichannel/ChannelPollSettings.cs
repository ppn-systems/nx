// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel;

/// <summary>Server switches of channel polls.</summary>
/// <param name="ReadEnabled">Whether an agent may ask the provider for the results of a poll (default off).</param>
public sealed record ChannelPollSettings(bool ReadEnabled)
{
    /// <summary>Environment variable that lets agents read the results of polls.</summary>
    public const string ReadEnabledVariable = "NX_CHANNEL_POLL_READ_ENABLED";

    /// <summary>Gets the default: everything off.</summary>
    public static ChannelPollSettings Default { get; } = new(false);

    /// <summary>Parses the raw environment value.</summary>
    /// <param name="readEnabled">Raw value of <see cref="ReadEnabledVariable"/>.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="InvalidOperationException">The value is invalid; the message names the variable only.</exception>
    public static ChannelPollSettings Parse(string? readEnabled)
    {
        if (string.IsNullOrWhiteSpace(readEnabled))
        {
            return Default;
        }

        string value = readEnabled.Trim();
        if (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1")
        {
            return new ChannelPollSettings(true);
        }

        return value.Equals("false", StringComparison.OrdinalIgnoreCase) || value == "0"
            ? Default
            : throw new InvalidOperationException($"Invalid {ReadEnabledVariable}: must be true, false, 1 or 0.");
    }
}
