// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;

namespace Nx.Application.Storage;

/// <summary>
/// Fail-closed inspector used in production when no sidecar internal URL is configured: every probe is unavailable
/// so no upload can be committed unverified.
/// </summary>
public sealed class UnavailableStoredObjectInspector : IStoredObjectInspector
{
    /// <inheritdoc />
    public Task<StoredObjectProbe> HeadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
        => Task.FromResult(new StoredObjectProbe(StoredObjectProbeStatus.Unavailable, 0, string.Empty));

    /// <inheritdoc />
    public Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
        => Task.FromResult(false);
}
