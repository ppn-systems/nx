// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>Standalone append-only audit port for events that happen outside another store's transaction (for example a failed sign-in).</summary>
public interface IIdentityAuditWriter
{
    /// <summary>Appends one audit entry strictly inside <paramref name="organizationId"/>.</summary>
    Task AppendAsync(OrganizationId organizationId, AuditLogEntry entry, CancellationToken ct = default);
}
