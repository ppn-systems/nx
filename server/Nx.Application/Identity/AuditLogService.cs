// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Contracts.Common;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Identity;

/// <summary>Lists the organization audit log for members holding <c>compliance.audit.read</c>.</summary>
public sealed class AuditLogService : IAuditLogService
{
    private const int MaxLimit = 100;

    private readonly IIdentityAuditReader _reader;

    /// <summary>Creates the service.</summary>
    public AuditLogService(IIdentityAuditReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<AuditLogListItem> Items, bool HasMore)> ListAsync(
        RequestContext context,
        AuditLogQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!context.Permissions.HasPermission(Permissions.ComplianceAuditRead))
        {
            return (OpStatus.Forbidden, [], false);
        }

        if (query.Limit < 1 || (query.FromUtc is { } from && query.ToUtc is { } to && from >= to))
        {
            return (OpStatus.Invalid, [], false);
        }

        int limit = Math.Min(query.Limit, MaxLimit);
        IReadOnlyList<AuditLogListItem> rows = await _reader
            .ListAuditLogAsync(context.OrganizationId, query with { Limit = limit + 1, ShowStaffRecords = context.Permissions.HasPermission(Permissions.StaffRecordRead), ShowFileLibrary = context.Permissions.HasPermission(Permissions.ComplianceFileRead) }, ct)
            .ConfigureAwait(false);

        if (rows.Count > limit)
        {
            List<AuditLogListItem> page = new(limit);
            for (int i = 0; i < limit; i++)
            {
                page.Add(rows[i]);
            }

            return (OpStatus.Ok, page, true);
        }

        return (OpStatus.Ok, rows, false);
    }
}
