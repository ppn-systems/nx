// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Audit;
using Nx.Socket.Identity.Compliance;

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>
/// One displayed audit entry: the entry, its sentence template key and the parsed detail.
/// </summary>
public sealed class AuditRow
{
    /// <summary>Initializes a row from <paramref name="entry"/>.</summary>
    public AuditRow(AuditEntrySnapshot entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        this.Entry = entry;
        this.ActionNumber = (byte)entry.Action;
        this.Detail = AuditDetail.Parse(entry.Detail);
        this.Category = AuditText.CategoryOf(entry.Action);
        this.SentenceKey = this.RefusalSentenceKey()
            ?? (entry.TargetMemberId == Guid.Empty && this.TargetText.Length == 0
                && AuditText.UnnamedSentenceKey(entry.Action) is { } unnamed
                    ? unnamed
                    : AuditText.SentenceKey(entry.Action));
    }

    /// <summary>Gets the entry.</summary>
    public AuditEntrySnapshot Entry { get; }

    /// <summary>Gets the sentence template key (<c>Audit_Sentence_Unknown</c> for an unknown action, the unnamed variant when the target has no name).</summary>
    public string SentenceKey { get; }

    /// <summary>Gets the numeric action, used by the fallback sentence "Hành động #N".</summary>
    public int ActionNumber { get; }

    /// <summary>Gets the parsed detail items.</summary>
    public AuditDetailItem[] Detail { get; }

    /// <summary>What the sentence names when no member is affected: the target's name, else the role code of the detail.</summary>
    public string TargetText
        => this.Entry.TargetDisplayName.Length > 0
            ? this.Entry.TargetDisplayName
            : Array.Find(this.Detail, static d => d.Key == "slug") is { Values: [var slug, ..] } ? slug : string.Empty;

    // The row of links given also stands for links refused: to closed files, or by the hour's limit.
    private string? RefusalSentenceKey()
        => this.Entry.Action == AuditAction.FileDeleted && Array.Exists(this.Detail, static d => d.Key == "fileLimit")
            ? "Audit_Sentence_107_Limit"
            : this.Entry.Action != AuditAction.FileLinksGiven ? null
            : Array.Exists(this.Detail, static d => d.Key == "fileLimit") ? "Audit_Sentence_104_Limit"
            : Array.Exists(this.Detail, static d => d.Key == "refusedCount") ? "Audit_Sentence_104_Refused"
            : null;

    /// <summary>Gets the mark of the entry.</summary>
    public AuditCategory Category { get; }

    /// <summary>Gets or sets a value indicating whether the detail row is expanded.</summary>
    public bool IsExpanded { get; set; }
}
