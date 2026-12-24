// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Exceptions;

namespace Nx.Socket.Trust;

/// <summary>
/// The one place that recognizes a server which could not prove the pinned key. Nalix has no typed error for it: every
/// failed proof is a <see cref="NetworkException"/> and only its message tells it from a dropped connection.
/// </summary>
public static class ServerKeyMismatch
{
    private const string Proved = "nx.server-key-proved";

    /// <summary>Records that <paramref name="exception"/> came after the server had proved its identity.</summary>
    public static void MarkProved(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        exception.Data[Proved] = true;
    }

    /// <summary>Returns <see langword="true"/> when the connect failed after the server had proved its identity.</summary>
    public static bool CameAfterProof(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Data.Contains(Proved);
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="exception"/> is a failed proof of the server's identity.</summary>
    public static bool IsMatch(Exception exception)
        => exception is NetworkException
            && (exception.Message.Contains("proof is invalid", StringComparison.OrdinalIgnoreCase)
                || exception.Message.Contains("Man-in-the-Middle", StringComparison.OrdinalIgnoreCase));
}
