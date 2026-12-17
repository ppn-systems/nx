// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Registry;

/// <summary>
/// Signed server activation artifact issued by the tenant registry.
/// </summary>
public sealed record ServerActivation
{
    /// <summary>Assigned server identifier.</summary>
    public required string ServerId { get; init; }

    /// <summary>Optional bound tenant registry organization identifier (null for shared SaaS nodes).</summary>
    public string? RegistryOrganizationId { get; init; }

    /// <summary>Canonical activation proof payload bytes.</summary>
    public required byte[] ProofBytes { get; init; }

    /// <summary>ECDSA P-256 signature bytes over <see cref="ProofBytes"/>.</summary>
    public required byte[] Signature { get; init; }

    /// <summary>Tenant registry root public key identifier used to verify <see cref="Signature"/>.</summary>
    public required string SignatureKeyId { get; init; }

    /// <summary>Activation expiration timestamp (UTC).</summary>
    public DateTimeOffset NotAfter { get; init; }
}
