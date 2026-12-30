// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Papers section of a staff record; the number itself is never here.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffPapersWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffPapersWire Create() => new();

    /// <summary>Kind of paper.</summary>
    [SerializeOrder(0)]
    public StaffPaperKind Kind { get; set; }

    /// <summary>Whether a number is entered.</summary>
    [SerializeOrder(1)]
    public bool HasIdNumber { get; set; }

    /// <summary>Issue date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(2)]
    public int IssueDate { get; set; }

    /// <summary>Issue place.</summary>
    [SerializeOrder(3)]
    public string IssuePlace { get; set; } = string.Empty;

    /// <summary>Expiry as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(4)]
    public int Expiry { get; set; }
}
