// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identity.Audit;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>The detail of the audit rows of staff records and their files.</summary>
internal static class StaffRecordAuditDetail
{
    /// <summary>The names of the changed fields of a staff record, never their values.</summary>
    public static string StaffFieldsChanged(IReadOnlyList<string> fields)
        => AuditDetailJson.Write(w => AuditDetailJson.WriteWords(w, AuditDetailKeys.Fields, fields));

    /// <summary>The kind of staff-record row and what happened to it.</summary>
    public static string StaffRowChanged(string row, string change)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.Row, row);
            w.WriteString(AuditDetailKeys.Change, change);
        });

    /// <summary>A reminder of a staff record: its kind, and until when it is hidden (<c>yyyymmdd</c>, <c>0</c> for shown).</summary>
    public static string StaffReminderChanged(string reminder, int hiddenUntil)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.Reminder, reminder);
            w.WriteString(AuditDetailKeys.Change, hiddenUntil == 0 ? "shown" : "hidden");
            if (hiddenUntil != 0)
            {
                w.WriteNumber(AuditDetailKeys.HiddenUntil, hiddenUntil);
            }
        });

    /// <summary>Which protected value was opened, never the value.</summary>
    public static string StaffValueRevealed(string field)
        => AuditDetailJson.Write(w => w.WriteString(AuditDetailKeys.Value, field));

    /// <summary>
    /// The leaving date of a deleted record (<c>yyyymmdd</c>, <c>0</c> for none), the term applied and how many files of
    /// each kind went with it.
    /// </summary>
    public static string StaffRecordDeleted(int leavingDate, int termMonths, IReadOnlyList<StaffFileKind> files)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.LeavingDate, leavingDate);
            w.WriteNumber(AuditDetailKeys.TermMonths, termMonths);
            foreach (IGrouping<StaffFileKind, StaffFileKind> kind in files.GroupBy(k => k).OrderBy(g => g.Key))
            {
                w.WriteNumber(FilesKey(kind.Key), kind.Count());
            }
        });

    /// <summary>A file of a staff record that was added, opened, downloaded or deleted: its id and kind, never its name.</summary>
    public static string StaffFile(Guid fileId, StaffFileKind kind)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.FileId, fileId);
            w.WriteNumber(AuditDetailKeys.FileKind, (byte)kind);
        });

    /// <summary>A changed file: the names of the changed fields, and the kind before and after.</summary>
    public static string StaffFileChanged(Guid fileId, IReadOnlyList<string> fields, StaffFileKind before, StaffFileKind after)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.FileId, fileId);
            AuditDetailJson.WriteWords(w, AuditDetailKeys.Fields, fields);
            w.WriteStartObject(AuditDetailKeys.Before);
            w.WriteNumber(AuditDetailKeys.FileKind, (byte)before);
            w.WriteEndObject();
            w.WriteStartObject(AuditDetailKeys.After);
            w.WriteNumber(AuditDetailKeys.FileKind, (byte)after);
            w.WriteEndObject();
        });

    /// <summary>Old and new retention term of staff records in months; <c>0</c> is not set.</summary>
    public static string StaffRetentionChanged(int beforeMonths, int afterMonths)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.Before, beforeMonths);
            w.WriteNumber(AuditDetailKeys.After, afterMonths);
        });

    // NotGiven is refused before a file is stored and has no constant; it, like a kind of a newer release, keeps the same
    // form of key.
    private static string FilesKey(StaffFileKind kind)
        => kind switch
        {
            StaffFileKind.Contract => AuditDetailKeys.FilesContract,
            StaffFileKind.IdCardFront => AuditDetailKeys.FilesIdCardFront,
            StaffFileKind.IdCardBack => AuditDetailKeys.FilesIdCardBack,
            StaffFileKind.Degree => AuditDetailKeys.FilesDegree,
            StaffFileKind.Cv => AuditDetailKeys.FilesCv,
            StaffFileKind.Decision => AuditDetailKeys.FilesDecision,
            StaffFileKind.HealthCertificate => AuditDetailKeys.FilesHealthCertificate,
            StaffFileKind.Other => AuditDetailKeys.FilesOther,
            StaffFileKind.NotGiven => "files" + kind,
            _ => "files" + kind,
        };
}
