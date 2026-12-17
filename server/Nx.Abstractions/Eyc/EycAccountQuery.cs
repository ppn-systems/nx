// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Query payload for checking account registration with EYC.
/// </summary>
public sealed record EycAccountQuery
{
    /// <summary>External EYC organization identifier.</summary>
    public required string EycOrganizationId { get; init; }

    /// <summary>External identity provider name.</summary>
    public required string Provider { get; init; }

    /// <summary>Immutable issuer key (<c>google</c> or Entra <c>tid</c>).</summary>
    public required string IssuerKey { get; init; }

    /// <summary>Immutable subject identifier.</summary>
    public required string Subject { get; init; }

    /// <summary>Normalized email address for initial invite verification.</summary>
    public string? NormalizedEmail { get; init; }
}
