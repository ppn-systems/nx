// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>An event.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffEventWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffEventWire Create() => new();

    /// <summary>Row id.</summary>
    [SerializeOrder(0)]
    public Guid RowId { get; set; }

    /// <summary>Kind.</summary>
    [SerializeOrder(1)]
    public StaffEventKind Kind { get; set; }

    /// <summary>Date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(2)]
    public int Date { get; set; }

    /// <summary>Text.</summary>
    [SerializeOrder(3)]
    public string Text { get; set; } = string.Empty;
}
