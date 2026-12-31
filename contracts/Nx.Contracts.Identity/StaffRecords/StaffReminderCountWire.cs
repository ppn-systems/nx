// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>The figures of one kind of reminder.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffReminderCountWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffReminderCountWire Create() => new();

    /// <summary>The kind.</summary>
    [SerializeOrder(0)]
    public StaffReminderKind Kind { get; set; }

    /// <summary>Due and not hidden.</summary>
    [SerializeOrder(1)]
    public int Due { get; set; }

    /// <summary>Of those, expired or past the term.</summary>
    [SerializeOrder(2)]
    public int Over { get; set; }

    /// <summary>Hidden for now.</summary>
    [SerializeOrder(3)]
    public int Hidden { get; set; }
}
