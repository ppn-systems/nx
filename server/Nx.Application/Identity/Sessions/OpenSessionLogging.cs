// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Identity.Sessions;

/// <summary>Log definitions of the open-session pass (ids and exception type names only; EventId 3401).</summary>
internal static class OpenSessionLogging
{
    private static readonly Action<ILogger, Guid, string, Exception?> s_passFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Warning,
        new EventId(3401, nameof(OpenSessionPassFailed)),
        "Open session pass failed OrganizationId={OrganizationId} ExceptionType={ExceptionType}.");

    internal static void OpenSessionPassFailed(this ILogger logger, Guid organizationId, string exceptionType)
        => s_passFailed(logger, organizationId, exceptionType, null);
}
