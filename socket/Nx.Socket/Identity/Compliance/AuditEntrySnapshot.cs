// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Audit;

namespace Nx.Socket.Identity.Compliance;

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
