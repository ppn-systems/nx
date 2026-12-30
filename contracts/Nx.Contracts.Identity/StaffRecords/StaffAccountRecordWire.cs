// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>An account and the staff record linked to it.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffAccountRecordWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffAccountRecordWire Create() => new();

    /// <summary>Account.</summary>
    [SerializeOrder(0)]
    public Guid AccountMemberId { get; set; }

    /// <summary>Its record.</summary>
    [SerializeOrder(1)]
    public Guid RecordId { get; set; }
}
