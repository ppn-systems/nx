// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Storage;

/// <summary>
/// The stored object of a staff record file: its upload link, the check of what was uploaded and its download link. Only
/// the operations of staff files use it; no generic storage request serves these files.
/// </summary>
public interface IStaffFileTransfer
{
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
