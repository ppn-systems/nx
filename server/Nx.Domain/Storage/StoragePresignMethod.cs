// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Storage;

/// <summary>
/// The single vocabulary of HTTP verbs a <see cref="StoragePresignTicket"/> may authorize.
/// <see cref="Put"/> and <see cref="Get"/> are the only verbs ever returned to a client;
/// <see cref="Head"/> and <see cref="Delete"/> are signed by the Host for its own verification and sweep calls and are never returned to a client.
/// </summary>
public static class StoragePresignMethod
{
    /// <summary>Upload verb.</summary>
    public const string Put = "PUT";

    /// <summary>Download verb.</summary>
    public const string Get = "GET";

    /// <summary>Host-only object probe verb.</summary>
    public const string Head = "HEAD";

    /// <summary>Host-only object removal verb.</summary>
    public const string Delete = "DELETE";

    /// <summary>Returns whether <paramref name="method"/> is one of the four verbs (ordinal, no trimming, no case folding).</summary>
    public static bool IsKnown(string? method)
        => string.Equals(method, Put, StringComparison.Ordinal)
        || string.Equals(method, Get, StringComparison.Ordinal)
        || string.Equals(method, Head, StringComparison.Ordinal)
        || string.Equals(method, Delete, StringComparison.Ordinal);

    /// <summary>Returns whether <paramref name="method"/> may be handed to a client (<see cref="Put"/> or <see cref="Get"/>).</summary>
    public static bool IsClientMethod(string? method)
        => string.Equals(method, Put, StringComparison.Ordinal)
        || string.Equals(method, Get, StringComparison.Ordinal);
}
