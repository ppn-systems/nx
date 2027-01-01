// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Domain.Common;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Identity;

/// <summary>Lists the organization audit log for members holding <c>compliance.audit.read</c>.</summary>
public sealed class AuditLogService : IAuditLogService
{
    private const int MaxLimit = 100;

    private readonly IAuditLogReader _reader;

    /// <summary>Creates the service.</summary>
    public AuditLogService(IAuditLogReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<AuditLogListItem> Items, bool HasMore, PageTotal Total)> ListAsync(
        RequestContext context,
        AuditLogQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!context.Permissions.HasPermission(Permissions.ComplianceAuditRead))
        {
            return (OpStatus.Forbidden, [], false, default);
        }

        // None is what an empty list says, and no entry carries it.
        if (query.Limit < 1
            || (query.FromUtc is { } from && query.ToUtc is { } to && from >= to)
            || (query.BeforeId is not null && query.AfterId is not null)
            || query.Actions.Count > ListAuditLog.MaxActions
            || query.Actions.Any(static action => action == AuditAction.None || !Enum.IsDefined(action)))
        {
            return (OpStatus.Invalid, [], false, default);
        }

        int limit = Math.Min(query.Limit, MaxLimit);
        (IReadOnlyList<AuditLogListItem> rows, PageTotal total) = await _reader
            .ListAuditLogAsync(context.OrganizationId, query with { Limit = limit + 1, ShowStaffRecords = context.Permissions.HasPermission(Permissions.StaffRecordRead), ShowFileLibrary = context.Permissions.HasPermission(Permissions.ComplianceFileRead) }, ct)
            .ConfigureAwait(false);

        if (rows.Count <= limit)
        {
            return (OpStatus.Ok, rows, false, total);
        }

        // The row read beyond the page is the furthest from the cursor: the oldest, or going upwards the newest.
        int skip = query.AfterId is null ? 0 : rows.Count - limit;
        return (OpStatus.Ok, [.. rows.Skip(skip).Take(limit)], true, total);
    }
}
