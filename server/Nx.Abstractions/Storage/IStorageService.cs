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

    /// <summary>
    /// The same authorization and pending object as <see cref="RequestUploadAsync"/>, answered with a finished link.
    /// Only the organization's logo is accepted.
    /// </summary>
    Task<RequestObjectUploadLinkOutcome> RequestUploadLinkAsync(
        RequestContext context,
        RequestObjectUploadCommand command,
        CancellationToken ct = default);

    /// <summary>
    /// The same authorization as <see cref="RequestDownloadAsync"/>, answered with a finished link. Only the
    /// organization's logo is accepted.
    /// </summary>
    Task<RequestObjectDownloadLinkOutcome> RequestDownloadLinkAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default);

    /// <summary>
    /// The pending object and upload link of a staff record file. The caller has checked the member's rights and that the
    /// store encrypts.
    /// </summary>
    Task<RequestObjectUploadLinkOutcome> RequestStaffFileUploadLinkAsync(
        RequestContext context,
        string contentType,
        long sizeBytes,
        CancellationToken ct = default);

    /// <summary>
    /// Checks the stored object behind the caller's pending staff upload without committing it. <c>NotFound</c> when there
    /// is no such upload of theirs, <c>Unavailable</c> when the store cannot be asked in time.
    /// </summary>
    Task<OpStatus> VerifyStaffFileUploadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default);

    /// <summary>
    /// The download link of a committed staff record file. The caller has checked the member's rights; no other method
    /// hands one out.
    /// </summary>
    Task<RequestObjectDownloadLinkOutcome> IssueStaffFileLinkAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default);
}
