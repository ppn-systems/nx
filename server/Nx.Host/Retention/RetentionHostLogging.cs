// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Host.Retention;

/// <summary>
/// Log definitions for the retention worker (counts and exception type names only; EventIds 3201-3209). They use
/// <see cref="LoggerMessage.Define{T1}(LogLevel, EventId, string)"/> delegates (AOT-safe) like <c>OmnichannelHostLogging</c>.
/// </summary>
internal static class RetentionHostLogging
{
    private static readonly Action<ILogger, double, Exception?> s_workerStarted = LoggerMessage.Define<double>(
        LogLevel.Information,
        new EventId(3201, nameof(WorkerStarted)),
        "Retention purge worker started IntervalMinutes={IntervalMinutes}.");

    private static readonly Action<ILogger, Exception?> s_workerDisabled = LoggerMessage.Define(
        LogLevel.Information,
        new EventId(3202, nameof(WorkerDisabled)),
        "Retention purge worker disabled.");

    private static readonly Action<ILogger, string, Exception?> s_passFailed = LoggerMessage.Define<string>(
        LogLevel.Warning,
        new EventId(3203, nameof(PassFailed)),
        "Retention purge pass failed ExceptionType={ExceptionType}.");

    internal static void WorkerStarted(this ILogger logger, double intervalMinutes) => s_workerStarted(logger, intervalMinutes, null);

    internal static void WorkerDisabled(this ILogger logger) => s_workerDisabled(logger, null);

    internal static void PassFailed(this ILogger logger, string exceptionType) => s_passFailed(logger, exceptionType, null);
}
