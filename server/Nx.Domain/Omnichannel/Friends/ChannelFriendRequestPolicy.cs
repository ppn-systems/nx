// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>Pure rules of the manual friend lookup and friend request flow.</summary>
public static class ChannelFriendRequestPolicy
{
    /// <summary>Minimum time between two friend requests to the same contact from one account.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromHours(24);

    /// <summary>Window in which the daily cap and the block streak are counted.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>How long a successful lookup may be used to send a request.</summary>
    public static readonly TimeSpan LookupValidity = TimeSpan.FromMinutes(30);

    /// <summary>How long a queued command stays valid.</summary>
    public static readonly TimeSpan CommandLifetime = TimeSpan.FromSeconds(60);

    /// <summary>Extra time after <see cref="CommandLifetime"/> before an unanswered command and its pending row are expired by the Host.</summary>
    public static readonly TimeSpan ExpiryGrace = TimeSpan.FromSeconds(15);

    /// <summary>Error code of a row the Host expired because the connector never answered.</summary>
    public const string ExpiredErrorCode = "expired";

    /// <summary>Longest greeting in characters.</summary>
    public const int MaxGreetingChars = 120;

    /// <summary>Longest raw phone input in characters (untrimmed).</summary>
    public const int MaxPhoneInputChars = 24;

    /// <summary>Fewest digits in a phone number.</summary>
    public const int MinPhoneDigits = 9;

    /// <summary>Most digits in a phone number.</summary>
    public const int MaxPhoneDigits = 15;

    /// <summary>Normalizes a typed phone number to bare digits.</summary>
    /// <param name="input">Raw input.</param>
    /// <param name="digits">The digits, or empty when invalid.</param>
    /// <returns><see langword="true"/> when the input is a valid phone number.</returns>
    public static bool TryNormalizePhone(string? input, out string digits)
    {
        digits = string.Empty;
        if (input is null)
        {
            return false;
        }

        string trimmed = input.Trim();
        if (trimmed.Length > 0 && trimmed[0] == '+')
        {
            trimmed = trimmed[1..];
        }

        Span<char> buffer = stackalloc char[MaxPhoneInputChars + 1];
        int length = 0;
        foreach (char c in trimmed)
        {
            if (c is ' ' or '-' or '.' or '(' or ')')
            {
                continue;
            }

            if (c < '0' || c > '9' || length >= MaxPhoneDigits || length >= buffer.Length)
            {
                return false;
            }

            buffer[length++] = c;
        }

        if (length < MinPhoneDigits)
        {
            return false;
        }

        digits = new string(buffer[..length]);
        return true;
    }

    /// <summary>Normalizes a greeting; empty or whitespace means "use the provider default".</summary>
    /// <param name="input">Raw greeting.</param>
    /// <param name="greeting">The trimmed greeting, or <see langword="null"/> for the default.</param>
    /// <returns><see langword="true"/> when the greeting is acceptable.</returns>
    public static bool TryNormalizeGreeting(string? input, out string? greeting)
    {
        greeting = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return true;
        }

        string trimmed = input.Trim();
        if (trimmed.Length > MaxGreetingChars)
        {
            return false;
        }

        foreach (char c in trimmed)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        greeting = trimmed;
        return true;
    }

    /// <summary>Pause after blocked attempts: 0 none, 1 two minutes, 2 ten, 3 thirty, 4 or more six hours.</summary>
    /// <param name="blocksInWindow">Blocked rows in the window.</param>
    /// <returns>The pause measured from the latest blocked row.</returns>
    public static TimeSpan PauseFor(int blocksInWindow) => blocksInWindow switch
    {
        <= 0 => TimeSpan.Zero,
        1 => TimeSpan.FromMinutes(2),
        2 => TimeSpan.FromMinutes(10),
        3 => TimeSpan.FromMinutes(30),
        _ => TimeSpan.FromHours(6),
    };
}
