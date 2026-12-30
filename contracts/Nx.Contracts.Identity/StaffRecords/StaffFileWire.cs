// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>One file in the list of a record's files. It holds no link and no object id.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class StaffFileWire
{
    /// <summary>Factory method required by the Nalix serializer generator for nested reference types.</summary>
    public static StaffFileWire Create() => new();

    /// <summary>File id.</summary>
    [SerializeOrder(0)]
    public Guid FileId { get; set; }

    /// <summary>Kind.</summary>
    [SerializeOrder(1)]
    public StaffFileKind Kind { get; set; }

    /// <summary>Name; empty for the two ID card kinds and for a caller who may only see records.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Content type.</summary>
    [SerializeOrder(3)]
    public string ContentType { get; set; } = string.Empty;

    /// <summary>Size in bytes.</summary>
    [SerializeOrder(4)]
    public long SizeBytes { get; set; }

    /// <summary>When the file was added.</summary>
    [SerializeOrder(5)]
    public long CreatedAtUnixMs { get; set; }

    /// <summary>Who added it; empty after that member's erasure, and for a caller without manage or reveal.</summary>
    [SerializeOrder(6)]
    public string UploaderName { get; set; } = string.Empty;

    /// <summary>Contract row the file belongs to; <see cref="Guid.Empty"/> for none.</summary>
    [SerializeOrder(7)]
    public Guid ContractRowId { get; set; }

    /// <summary>Event the file belongs to; <see cref="Guid.Empty"/> for none.</summary>
    [SerializeOrder(8)]
    public Guid EventRowId { get; set; }

    /// <summary>Version of the file, sent with a change.</summary>
    [SerializeOrder(9)]
    public long Version { get; set; }
}
