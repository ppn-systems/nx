// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>An audit entry plus display names resolved at read time (never stored in the log).</summary>
public sealed record AuditLogListItem
{
    /// <summary>The audit entry.</summary>
    public required AuditLogEntry Entry { get; init; }

    /// <summary>Actor display name, or empty when unknown.</summary>
    public string ActorDisplayName { get; init; } = string.Empty;

    /// <summary>Target member display name, or empty when unknown.</summary>
    public string TargetMemberDisplayName { get; init; } = string.Empty;
}
