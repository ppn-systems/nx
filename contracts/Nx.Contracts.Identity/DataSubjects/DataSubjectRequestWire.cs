// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity.DataSubjects;

/// <summary>
/// Packable wire form of one data-subject request (ids, enums, counters and timestamps only; never names or e-mails).
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DataSubjectRequestWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static DataSubjectRequestWire Create() => new();

    /// <summary>Request identifier (UUIDv7, also the keyset cursor).</summary>
    [SerializeOrder(0)]
    public Guid RequestId { get; set; }

    /// <summary>Request kind.</summary>
    [SerializeOrder(1)]
    public DataSubjectRequestKind Kind { get; set; }

    /// <summary>Request status.</summary>
    [SerializeOrder(2)]
    public DataSubjectRequestStatus Status { get; set; }

    /// <summary>Subject member, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(3)]
    public Guid SubjectMemberId { get; set; }

    /// <summary>Creation time as Unix milliseconds (UTC).</summary>
    [SerializeOrder(4)]
    public long RequestedAtUnixMs { get; set; }

    /// <summary>Response deadline as Unix milliseconds (UTC).</summary>
    [SerializeOrder(5)]
    public long DueAtUnixMs { get; set; }

    /// <summary>Export expiry as Unix milliseconds (UTC), or <c>0</c>.</summary>
    [SerializeOrder(6)]
    public long ExpiresAtUnixMs { get; set; }

    /// <summary>Export size in bytes, or <c>0</c>.</summary>
    [SerializeOrder(7)]
    public long ResultSizeBytes { get; set; }

    /// <summary>True when the deadline passed while the request is still queued or running (server-computed).</summary>
    [SerializeOrder(8)]
    public bool IsOverdue { get; set; }
}
