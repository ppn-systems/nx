// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Identity.Members;

namespace Nx.Abstractions.Identity.Members;

/// <summary>
/// Result of loading or updating a member profile.
/// </summary>
public sealed record MemberProfileOutcome
{
    /// <summary>Operation status.</summary>
    public OpStatus Status { get; init; }

    /// <summary>Resolved member record when <see cref="Status"/> is <see cref="OpStatus.Ok"/>.</summary>
    public MemberRecord? Member { get; init; }
}
