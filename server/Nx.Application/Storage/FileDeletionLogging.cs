// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Storage;

/// <summary>Log definitions for the deletion of files (organization id and exception type name only; EventId 2280).</summary>
internal static class FileDeletionLogging
{
    private static readonly Action<ILogger, Guid, string, Exception?> s_databaseFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Warning,
        new EventId(2280, nameof(FileDeletionDatabaseFailed)),
        "Deleting a file failed in the database OrganizationId={OrganizationId}, ExceptionType={ExceptionType}.");

    public static void FileDeletionDatabaseFailed(this ILogger logger, Guid organizationId, string exceptionType)
        => s_databaseFailed(logger, organizationId, exceptionType, null);
}
