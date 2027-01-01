// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>The question before a repeated row is deleted.</summary>
public sealed class StaffRowDeletion
{
    internal StaffRowDeletion(StaffRowKind kind, Guid rowId, long version)
    {
        this.Kind = kind;
        this.RowId = rowId;
        this.Version = version;
    }

    /// <summary>Gets the kind of row.</summary>
    public StaffRowKind Kind { get; }

    /// <summary>Gets the row.</summary>
    public Guid RowId { get; }

    internal long Version { get; set; }

    /// <summary>Returns the annexes that go with a contract.</summary>
    public IReadOnlyList<StaffContract> Annexes(StaffRecordSnapshot record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return this.Kind == StaffRowKind.Contract ? [.. record.Contracts.Where(r => r.ContractRowId == this.RowId)] : [];
    }

    internal bool IsStoredIn(StaffRecordSnapshot record)
        => this.Kind switch
        {
            StaffRowKind.Contract => record.Contracts.Any(r => r.RowId == this.RowId),
            StaffRowKind.Pay => record.Pay.Any(r => r.RowId == this.RowId),
            StaffRowKind.Event => record.Events.Any(r => r.RowId == this.RowId),
            StaffRowKind.Year => record.Years.Any(r => r.RowId == this.RowId),
            StaffRowKind.NotGiven or _ => false,
        };
}
