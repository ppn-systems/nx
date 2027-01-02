// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Context;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identity.Audit;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>The audit row of an action on one staff record.</summary>
internal static class StaffRecordAudit
{
    // The record is the target, never a member: everybody who reads the audit log would learn whose record it was.
    public static AuditLogEntry Entry(RequestContext context, AuditAction action, Guid recordId, string? detail, DateTimeOffset now)
        => AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            action,
            now,
            detailJson: detail,
            targetKind: AuditTargetKind.StaffRecord,
            targetId: recordId);
}
