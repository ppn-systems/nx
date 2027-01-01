// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>Log definitions of staff records (ids and field numbers only; EventIds 3420–3421).</summary>
internal static class StaffRecordLogging
{
    private static readonly Action<ILogger, Guid, Exception?> s_keyMismatch = LoggerMessage.Define<Guid>(
        LogLevel.Error,
        new EventId(3420, nameof(StaffRecordKeyMismatch)),
        "NX_STAFF_RECORD_KEY does not open what OrganizationId={OrganizationId} stored; protected values are unavailable.");

    private static readonly Action<ILogger, Guid, Guid, int, Exception?> s_unreadable = LoggerMessage.Define<Guid, Guid, int>(
        LogLevel.Error,
        new EventId(3421, nameof(StaffValueUnreadable)),
        "A protected staff value does not open OrganizationId={OrganizationId} RecordId={RecordId} Field={Field}.");

    internal static void StaffRecordKeyMismatch(this ILogger logger, Guid organizationId)
        => s_keyMismatch(logger, organizationId, null);

    internal static void StaffValueUnreadable(this ILogger logger, Guid organizationId, Guid recordId, int field)
        => s_unreadable(logger, organizationId, recordId, field, null);
}
