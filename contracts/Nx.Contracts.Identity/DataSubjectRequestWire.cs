// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Identity;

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

    /// <summary>Subject customer contact, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(4)]
    public Guid SubjectContactId { get; set; }

    /// <summary>Administrator who created the request.</summary>
    [SerializeOrder(5)]
    public Guid RequestedBy { get; set; }

    /// <summary>Creation time as Unix milliseconds (UTC).</summary>
    [SerializeOrder(6)]
    public long RequestedAtUnixMs { get; set; }

    /// <summary>Response deadline as Unix milliseconds (UTC).</summary>
    [SerializeOrder(7)]
    public long DueAtUnixMs { get; set; }

    /// <summary>Completion time as Unix milliseconds (UTC), or <c>0</c>.</summary>
    [SerializeOrder(8)]
    public long CompletedAtUnixMs { get; set; }

    /// <summary>Export expiry as Unix milliseconds (UTC), or <c>0</c>.</summary>
    [SerializeOrder(9)]
    public long ExpiresAtUnixMs { get; set; }

    /// <summary>Export size in bytes, or <c>0</c>.</summary>
    [SerializeOrder(10)]
    public long ResultSizeBytes { get; set; }

    /// <summary>Failure code of a failed request, or <c>0</c>.</summary>
    [SerializeOrder(11)]
    public byte FailureCode { get; set; }

    /// <summary>True when the deadline passed while the request is still queued or running (server-computed).</summary>
    [SerializeOrder(12)]
    public bool IsOverdue { get; set; }
}
