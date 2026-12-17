// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>
/// Immutable binding between an external IdP subject and an organization member.
/// </summary>
public sealed record ExternalIdentityRecord
{
    /// <summary>External identity provider.</summary>
    public required IdentityProviderKind Provider { get; init; }

    /// <summary>Immutable issuer key (<c>google</c> or Entra <c>tid</c>).</summary>
    public required string IssuerKey { get; init; }

    /// <summary>Immutable IdP subject (<c>sub</c> for Google, <c>oid</c> for Entra).</summary>
    public required string Subject { get; init; }

    /// <summary>Bound organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Bound member identifier.</summary>
    public required MemberId MemberId { get; init; }

    /// <summary>Timestamp when the binding was created (UTC).</summary>
    public DateTimeOffset BoundAt { get; init; }

    /// <summary>Last sign-in timestamp (UTC).</summary>
    public DateTimeOffset LastSeenAt { get; init; }
}
