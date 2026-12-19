// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Handlers.Throttling;

/// <summary>
/// Opcode and scope only: addresses and connection endpoints are personal data and are never logged.
/// Uses the AOT-safe <see cref="LoggerMessage.Define{T1,T2,T3}(LogLevel, EventId, string)"/> delegate because the architecture
/// rule keeps every source-generated logger declaration in <c>Internal/Logging.cs</c>, which is outside this prompt's declared paths.
/// </summary>
internal static class ThrottlingLog
{
    private static readonly Action<ILogger, ushort, RateLimitScope, int, Exception?> s_rateLimited =
        LoggerMessage.Define<ushort, RateLimitScope, int>(
            LogLevel.Debug,
            new EventId(7301, nameof(RateLimited)),
            "Rate limited opcode 0x{OpCode:X4} at {Scope} scope; retry after {RetryAfterMs} ms.");

    public static void RateLimited(this ILogger logger, ushort opCode, RateLimitScope scope, int retryAfterMs)
        => s_rateLimited(logger, opCode, scope, retryAfterMs, null);
}
