// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Host.DataSubjects;

/// <summary>
/// Log definitions for the data-subject worker (counts, ids and exception type names only; EventIds 3301-3309).
/// </summary>
internal static class DataSubjectHostLogging
{
    private static readonly Action<ILogger, double, Exception?> s_workerStarted = LoggerMessage.Define<double>(
        LogLevel.Information,
        new EventId(3301, nameof(WorkerStarted)),
        "Data-subject worker started PollSeconds={PollSeconds}.");

    private static readonly Action<ILogger, Guid, string, Exception?> s_organizationFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Warning,
        new EventId(3302, nameof(OrganizationFailed)),
        "Data-subject tick failed OrganizationId={OrganizationId} ExceptionType={ExceptionType}.");

    private static readonly Action<ILogger, string, Exception?> s_tickFailed = LoggerMessage.Define<string>(
        LogLevel.Warning,
        new EventId(3303, nameof(TickFailed)),
        "Data-subject tick failed ExceptionType={ExceptionType}.");

    internal static void WorkerStarted(this ILogger logger, double pollSeconds) => s_workerStarted(logger, pollSeconds, null);

    internal static void OrganizationFailed(this ILogger logger, Guid organizationId, string exceptionType) => s_organizationFailed(logger, organizationId, exceptionType, null);

    internal static void TickFailed(this ILogger logger, string exceptionType) => s_tickFailed(logger, exceptionType, null);
}
