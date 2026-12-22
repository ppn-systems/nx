// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Storage;

/// <summary>Outcome class of a stored-object probe.</summary>
public enum StoredObjectProbeStatus
{
    /// <summary>The object exists; size and content type are populated.</summary>
    Found = 0,

    /// <summary>The object definitely does not exist.</summary>
    Missing = 1,

    /// <summary>The object store could not be reached or answered with an error; nothing is known.</summary>
    Unavailable = 2,
}

/// <summary>Result of probing a stored object.</summary>
/// <param name="Status">Probe outcome.</param>
/// <param name="SizeBytes">Stored size in bytes (only meaningful when <see cref="StoredObjectProbeStatus.Found"/>).</param>
/// <param name="ContentType">Stored normalized content type (only meaningful when <see cref="StoredObjectProbeStatus.Found"/>).</param>
public readonly record struct StoredObjectProbe(StoredObjectProbeStatus Status, long SizeBytes, string ContentType);

/// <summary>
/// Inspects and deletes objects in private object storage without the Host holding any storage credentials
/// (implemented through the sidecar's presign handoff).
/// </summary>
public interface IStoredObjectInspector
{
    /// <summary>Probes the stored object (size and content type) for <paramref name="objectKey"/>.</summary>
    Task<StoredObjectProbe> HeadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct);

    /// <summary>Deletes the stored object; returns <see langword="true"/> when it is gone (including already missing).</summary>
    Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct);
}
