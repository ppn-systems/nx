// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel;

/// <summary>Server switches of channel polls.</summary>
/// <param name="ReadEnabled">Whether an agent may ask the provider for the results of a poll (default off).</param>
/// <param name="ActionsEnabled">Whether an agent may vote, end and create polls (default off; needs reading).</param>
public sealed record ChannelPollSettings(bool ReadEnabled, bool ActionsEnabled = false)
{
    /// <summary>Environment variable that lets agents read the results of polls.</summary>
    public const string ReadEnabledVariable = "NX_CHANNEL_POLL_READ_ENABLED";

    /// <summary>Environment variable that lets agents vote, end and create polls.</summary>
    public const string ActionsEnabledVariable = "NX_CHANNEL_POLL_ACTIONS_ENABLED";

    /// <summary>Gets the default: everything off.</summary>
    public static ChannelPollSettings Default { get; } = new(false);

    /// <summary>Parses the raw environment values.</summary>
    /// <param name="readEnabled">Raw value of <see cref="ReadEnabledVariable"/>.</param>
    /// <param name="actionsEnabled">Raw value of <see cref="ActionsEnabledVariable"/>.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="InvalidOperationException">A value is invalid, or acting is on without reading; the message names the variables only.</exception>
    public static ChannelPollSettings Parse(string? readEnabled, string? actionsEnabled = null)
    {
        bool read = ParseSwitch(ReadEnabledVariable, readEnabled);
        bool actions = ParseSwitch(ActionsEnabledVariable, actionsEnabled);
        return actions && !read
            ? throw new InvalidOperationException($"{ActionsEnabledVariable} needs {ReadEnabledVariable}: set both or neither.")
            : new ChannelPollSettings(read, actions);
    }

    private static bool ParseSwitch(string variable, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string value = raw.Trim();
        if (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1")
        {
            return true;
        }

        return value.Equals("false", StringComparison.OrdinalIgnoreCase) || value == "0"
            ? false
            : throw new InvalidOperationException($"Invalid {variable}: must be true, false, 1 or 0.");
    }
}
