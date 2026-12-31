// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>Server settings of the friend lookup and friend request flow.</summary>
public sealed record ChannelFriendRequestSettings
{
    /// <summary>Environment variable that switches the feature; unset or empty is on.</summary>
    public const string EnabledVariable = "NX_FRIEND_REQUEST_ENABLED";

    /// <summary>Environment variable that sets the per-account daily limit.</summary>
    public const string DailyCapVariable = "NX_FRIEND_REQUEST_DAILY_CAP";

    /// <summary>Lowest allowed daily limit.</summary>
    public const int MinDailyCap = 1;

    /// <summary>Highest allowed daily limit.</summary>
    public const int MaxDailyCap = 100;

    /// <summary>Initializes the settings.</summary>
    /// <param name="enabled">Whether the feature is on (default on).</param>
    /// <param name="dailyCap">Lookups and sends allowed per channel account in 24 hours, each counted separately.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dailyCap"/> is outside the bounds.</exception>
    public ChannelFriendRequestSettings(bool enabled, int dailyCap)
    {
        if (dailyCap < MinDailyCap || dailyCap > MaxDailyCap)
        {
            throw new ArgumentOutOfRangeException(nameof(dailyCap));
        }

        this.Enabled = enabled;
        this.DailyCap = dailyCap;
    }

    /// <summary>Gets the enabled, 30 per day default.</summary>
    public static ChannelFriendRequestSettings Default { get; } = new(true, 30);

    /// <summary>Gets a value indicating whether the feature is on.</summary>
    public bool Enabled { get; }

    /// <summary>Gets the per-account daily limit.</summary>
    public int DailyCap { get; }

    /// <summary>Parses the two raw environment values.</summary>
    /// <param name="enabled">Raw enabled value.</param>
    /// <param name="dailyCap">Raw daily cap.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="InvalidOperationException">A value is invalid; the message names the variable and range only.</exception>
    public static ChannelFriendRequestSettings Parse(string? enabled, string? dailyCap)
    {
        bool isEnabled = Default.Enabled;
        if (!string.IsNullOrWhiteSpace(enabled))
        {
            string value = enabled.Trim();
            if (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1")
            {
                isEnabled = true;
            }
            else if (value.Equals("false", StringComparison.OrdinalIgnoreCase) || value == "0")
            {
                isEnabled = false;
            }
            else
            {
                throw new InvalidOperationException($"Invalid {EnabledVariable}: must be true, false, 1 or 0.");
            }
        }

        int cap = Default.DailyCap;
        if (!string.IsNullOrWhiteSpace(dailyCap))
        {
            if (!int.TryParse(dailyCap.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                || parsed < MinDailyCap || parsed > MaxDailyCap)
            {
                throw new InvalidOperationException(
                    $"Invalid {DailyCapVariable}: must be an integer from {MinDailyCap.ToString(CultureInfo.InvariantCulture)} to {MaxDailyCap.ToString(CultureInfo.InvariantCulture)}.");
            }

            cap = parsed;
        }

        return new ChannelFriendRequestSettings(isEnabled, cap);
    }
}
