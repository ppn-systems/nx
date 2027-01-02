// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>Which of two records of one person stays, and what it takes over from the other.</summary>
internal static class StaffRecordMerge
{
    // Nothing entered but the name and the contact e-mail, no row, no file, nobody's manager. An account is not "entered":
    // the record that stays takes it over.
    private static bool IsEmpty(StaffMergeCandidate candidate)
    {
        StaffRecordAggregate a = candidate.Aggregate;
        StaffRecord r = a.Record;
        StaffRecord blank = new()
        {
            Id = r.Id,
            MemberId = r.MemberId,
            Name = r.Name,
            Email = r.Email,
            Version = r.Version,
        };
        return r.RemovableAsMistake && r == blank
            && a.Contracts.Count == 0 && a.Pay.Count == 0 && a.Events.Count == 0 && a.Years.Count == 0
            && !candidate.HasFiles && !candidate.IsManager;
    }

    public static StaffMergeDecision Merge(RequestContext context, StaffMergeCandidate first, StaffMergeCandidate second, DateTimeOffset now)
    {
        // When both are empty the second goes.
        (StaffMergeCandidate kept, StaffMergeCandidate gone) = IsEmpty(second) ? (first, second) : (second, first);
        StaffRecord stays = kept.Aggregate.Record;
        StaffRecord goes = gone.Aggregate.Record;
        if (!IsEmpty(gone) || (stays.MemberId is not null && goes.MemberId is not null) || kept.Aggregate.LegalHold)
        {
            return new StaffMergeDecision(OpStatus.Conflict);
        }

        StaffRecord merged = stays with
        {
            MemberId = stays.MemberId ?? goes.MemberId,
            Email = stays.Email.Length == 0 ? goes.Email : stays.Email,
        };
        List<AuditFieldName> fields = [.. StaffRecordEditor.Changes(stays, merged).Select(static f => f.Field)];
        List<AuditLogEntry> audits =
        [
            StaffRecordAudit.Entry(
                context,
                AuditAction.StaffRecordDeleted,
                goes.Id,
                StaffRecordAuditDetail.StaffRecordDeleted(StaffRecordPolicy.ToWireDate(goes.LeavingDate), gone.Aggregate.RetentionMonths, []),
                now),
        ];
        if (fields.Count > 0)
        {
            audits.Add(StaffRecordAudit.Entry(context, AuditAction.StaffRecordChanged, stays.Id, StaffRecordAuditDetail.StaffFieldsChanged(fields), now));
        }

        return new StaffMergeDecision(OpStatus.Ok, merged, fields.Count > 0, goes.Id, audits);
    }
}
