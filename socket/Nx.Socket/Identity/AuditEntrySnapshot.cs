// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Identity.Audit;

namespace Nx.Socket.Identity;

/// <summary>
/// Immutable audit log entry returned by <c>ListAuditLog</c>.
/// </summary>
public sealed record AuditEntrySnapshot(
    Guid Id,
    long CreatedAtUnixMs,
    AuditAction Action,
    Guid ActorMemberId,
    string ActorDisplayName,
    AuditTargetKind TargetKind,
    Guid TargetId,
    Guid TargetMemberId,
    string TargetDisplayName,
    string Detail);
