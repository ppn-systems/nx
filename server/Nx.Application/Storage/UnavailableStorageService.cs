// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Application.Storage;

/// <summary>
/// Fail-closed storage service used when no ticket signer is configured: every request is answered with
/// <see cref="OpStatus.Unavailable"/>, no ticket is issued and no store is touched.
/// </summary>
public sealed class UnavailableStorageService : IStorageService
{
    /// <inheritdoc />
    public Task<RequestObjectUploadOutcome> RequestUploadAsync(
        RequestContext context,
        RequestObjectUploadCommand command,
        CancellationToken ct = default)
        => Task.FromResult(new RequestObjectUploadOutcome { Status = OpStatus.Unavailable });

    /// <inheritdoc />
    public Task<OpStatus> CompleteUploadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
        => Task.FromResult(OpStatus.Unavailable);

    /// <inheritdoc />
    public Task<RequestObjectDownloadOutcome> RequestDownloadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
        => Task.FromResult(new RequestObjectDownloadOutcome { Status = OpStatus.Unavailable });

    /// <inheritdoc />
    public Task<RequestObjectUploadLinkOutcome> RequestUploadLinkAsync(
        RequestContext context,
        RequestObjectUploadCommand command,
        CancellationToken ct = default)
        => Task.FromResult(new RequestObjectUploadLinkOutcome { Status = OpStatus.Unavailable });

    /// <inheritdoc />
    public Task<RequestObjectDownloadLinkOutcome> RequestDownloadLinkAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
        => Task.FromResult(new RequestObjectDownloadLinkOutcome { Status = OpStatus.Unavailable });

    /// <inheritdoc />
    public Task<RequestObjectUploadLinkOutcome> RequestStaffFileUploadLinkAsync(
        RequestContext context,
        string contentType,
        long sizeBytes,
        CancellationToken ct = default)
        => Task.FromResult(new RequestObjectUploadLinkOutcome { Status = OpStatus.Unavailable });

    /// <inheritdoc />
    public Task<OpStatus> VerifyStaffFileUploadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
        => Task.FromResult(OpStatus.Unavailable);

    /// <inheritdoc />
    public Task<RequestObjectDownloadLinkOutcome> IssueStaffFileLinkAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
        => Task.FromResult(new RequestObjectDownloadLinkOutcome { Status = OpStatus.Unavailable });
}
