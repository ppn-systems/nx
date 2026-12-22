// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Storage;

/// <summary>
/// Application service issuing authorized upload/download presign tickets for private S3 storage.
/// </summary>
public interface IStorageService
{
    /// <summary>Authorizes and creates a pending storage object and short-lived upload ticket.</summary>
    Task<RequestObjectUploadOutcome> RequestUploadAsync(
        RequestContext context,
        RequestObjectUploadCommand command,
        CancellationToken ct = default);

    /// <summary>Confirms that the uploader completed uploading <paramref name="objectId"/>.</summary>
    Task<OpStatus> CompleteUploadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default);

    /// <summary>Authorizes and issues a short-lived download ticket for <paramref name="objectId"/>.</summary>
    Task<RequestObjectDownloadOutcome> RequestDownloadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default);
}
