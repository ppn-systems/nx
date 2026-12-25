// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Sessions;

/// <summary>How a request for the server's half of the key of the data on this device ended.</summary>
public enum KeyShareStatus
{
    /// <summary>The server gave the value.</summary>
    Received = 0,

    /// <summary>The server refused for the member's own state; asking again would not help.</summary>
    Refused = 1,

    /// <summary>No value this time (no answer, a limit, a fault, a connection that dropped); ask again.</summary>
    TryAgain = 2,
}

/// <summary>The server's value, or why there is none.</summary>
/// <param name="Status">How the request ended.</param>
/// <param name="Value">The secret value when <paramref name="Status"/> is <see cref="KeyShareStatus.Received"/>, otherwise empty. The caller zeroes it.</param>
public readonly record struct KeyShareReply(KeyShareStatus Status, byte[] Value)
{
    /// <summary>No value this time.</summary>
    public static KeyShareReply TryAgain => new(KeyShareStatus.TryAgain, []);
}
