// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Account registration record returned by EYC.
/// </summary>
public sealed record EycAccount
{
    /// <summary>External EYC account identifier.</summary>
    public required string EycAccountId { get; init; }

    /// <summary>Account registration status.</summary>
    public required EycAccountStatus Status { get; init; }

    /// <summary>Timestamp when EYC issued this assertion (UTC).</summary>
    public DateTimeOffset IssuedAt { get; init; }
}
