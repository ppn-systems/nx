// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Socket.Identity;

namespace Nx.Web.ViewModels.Screens;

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
        this.SentenceKey = AuditText.SentenceKey(entry.Action);
        this.ActionNumber = (byte)entry.Action;
        this.Detail = AuditDetail.Parse(entry.Detail);
    }

    /// <summary>Gets the entry.</summary>
    public AuditEntrySnapshot Entry { get; }

    /// <summary>Gets the sentence template key (<c>Audit_Sentence_Unknown</c> for an unknown action).</summary>
    public string SentenceKey { get; }

    /// <summary>Gets the numeric action, used by the fallback sentence "Hành động #N".</summary>
    public int ActionNumber { get; }

    /// <summary>Gets the parsed detail items.</summary>
    public AuditDetailItem[] Detail { get; }

    /// <summary>Gets or sets a value indicating whether the detail row is expanded.</summary>
    public bool IsExpanded { get; set; }
}
