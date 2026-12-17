// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Registry;

/// <summary>
/// Query payload for checking organization registration with the tenant registry.
/// </summary>
public sealed record RegistryOrganizationQuery
{
    /// <summary>External tenant registry organization identifier.</summary>
    public string? RegistryOrganizationId { get; init; }

    /// <summary>Identity provider issuer key (<c>google</c> or Entra <c>tid</c>).</summary>
    public string? IdpIssuerKey { get; init; }

    /// <summary>Google Workspace hosted domain (<c>hd</c>), if applicable.</summary>
    public string? GoogleHostedDomain { get; init; }

    /// <summary>Identifier of the querying Nx server.</summary>
    public required string ServerId { get; init; }
}
