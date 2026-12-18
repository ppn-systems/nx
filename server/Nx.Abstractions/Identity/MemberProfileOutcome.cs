// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Common;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Identity;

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
