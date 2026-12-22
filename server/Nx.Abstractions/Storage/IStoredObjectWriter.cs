// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Storage;

/// <summary>
/// Host-side object writer that never holds S3 credentials: it goes through the sidecar presign handoff.
/// Used only for generated data-subject exports.
/// </summary>
public interface IStoredObjectWriter
{
    /// <summary>PUTs <paramref name="length"/> bytes of <paramref name="content"/>; returns false on any failure (never throws response data).</summary>
    Task<bool> PutAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        string objectKey,
        string contentType,
        Stream content,
        long length,
        CancellationToken ct);

    /// <summary>Presigns a short-lived GET URL for a stored object, or returns null when unavailable. The URL is a bearer credential; never log it.</summary>
    Task<string?> PresignDownloadAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        string objectKey,
        string contentType,
        long sizeBytes,
        CancellationToken ct);
}
