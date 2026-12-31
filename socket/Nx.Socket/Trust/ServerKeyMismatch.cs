// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Exceptions;

namespace Nx.Socket.Trust;

/// <summary>
/// The one place that recognizes a server which could not prove the pinned key. Nalix throws
/// <see cref="ServerIdentityException"/> for it; any other <see cref="NetworkException"/> is a connection problem.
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
        => exception is ServerIdentityException;
}
