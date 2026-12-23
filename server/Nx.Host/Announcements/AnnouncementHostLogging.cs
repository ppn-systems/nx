// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Host.Announcements;

/// <summary>Log definitions for the announcement worker (ids and exception type names only; EventIds 3501-3509).</summary>
internal static class AnnouncementHostLogging
{
    private static readonly Action<ILogger, Guid, string, Exception?> s_passFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Warning,
        new EventId(3501, nameof(AnnouncementPassFailed)),
        "Announcement pass failed OrganizationId={OrganizationId} ExceptionType={ExceptionType}.");

    internal static void AnnouncementPassFailed(this ILogger logger, Guid organizationId, string exceptionType)
        => s_passFailed(logger, organizationId, exceptionType, null);
}
