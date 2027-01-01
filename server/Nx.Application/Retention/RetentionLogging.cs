// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Retention;

/// <summary>
/// Log definitions for the steps of a retention pass (organization id, step name, exception type name and counts only; EventIds 2261-2264).
/// </summary>
internal static class RetentionLogging
{
    private static readonly Action<ILogger, Guid, string, string, Exception?> s_stepFailed = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Warning,
        new EventId(2261, nameof(RetentionStepFailed)),
        "Retention purge step failed OrganizationId={OrganizationId}, Step={Step}, ExceptionType={ExceptionType}.");

    private static readonly Action<ILogger, Guid, int, Exception?> s_passIncomplete = LoggerMessage.Define<Guid, int>(
        LogLevel.Warning,
        new EventId(2262, nameof(RetentionPassIncomplete)),
        "Retention purge incomplete OrganizationId={OrganizationId}, StepsFailed={StepsFailed}.");

    private static readonly Action<ILogger, Guid, Exception?> s_storeGivenUp = LoggerMessage.Define<Guid>(
        LogLevel.Warning,
        new EventId(2263, nameof(RetentionStoreGivenUp)),
        "Retention purge gave up the object store for this pass OrganizationId={OrganizationId}.");

    private static readonly Action<ILogger, Guid, int, Exception?> s_peopleForgotten = LoggerMessage.Define<Guid, int>(
        LogLevel.Information,
        new EventId(2264, nameof(RetentionFriendRequestPeopleForgotten)),
        "Retention purge emptied friend requests OrganizationId={OrganizationId}, FriendRequests={FriendRequests}.");

    internal static void RetentionFriendRequestPeopleForgotten(this ILogger logger, Guid organizationId, int count)
        => s_peopleForgotten(logger, organizationId, count, null);

    internal static void RetentionStoreGivenUp(this ILogger logger, Guid organizationId)
        => s_storeGivenUp(logger, organizationId, null);

    internal static void RetentionStepFailed(this ILogger logger, Guid organizationId, string step, string exceptionType)
        => s_stepFailed(logger, organizationId, step, exceptionType, null);

    internal static void RetentionPassIncomplete(this ILogger logger, Guid organizationId, int stepsFailed)
        => s_passIncomplete(logger, organizationId, stepsFailed, null);
}
