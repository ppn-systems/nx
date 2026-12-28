// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Host.Composition;

/// <summary>Log lines of the migration job.</summary>
internal static class MigrationLogging
{
    // A table or a kind of lock, never data of a row.
    private static readonly Action<ILogger, string, string, string, Exception?> s_gaveUpOnLock =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Critical,
            new EventId(3701, nameof(MigrationGaveUpOnLock)),
            "Migration gave up waiting for a lock that another session holds, such as a backup or a long query " +
            "(Script={Script}, WaitedFor={WaitedFor}, SqlState={SqlState}). Nothing of this script was applied; " +
            "running the migration again is safe.");

    public static void MigrationGaveUpOnLock(this ILogger logger, string script, string waitedFor, string sqlState)
        => s_gaveUpOnLock(logger, script, waitedFor, sqlState, null);
}
