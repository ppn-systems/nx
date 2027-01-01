// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Socket.Connection.Abstractions;

namespace Nx.Shell.Services.Session;

/// <summary>Forwards the socket's rate-limit signal; no-op when the socket has no such capability.</summary>
internal static class RateLimitRelay
{
    internal static void Add(object socket, Action? handler)
    {
        if (socket is IRateLimitSignal signal)
        {
            signal.RateLimitRejected += handler;
        }
    }

    internal static void Remove(object socket, Action? handler)
    {
        if (socket is IRateLimitSignal signal)
        {
            signal.RateLimitRejected -= handler;
        }
    }
}
