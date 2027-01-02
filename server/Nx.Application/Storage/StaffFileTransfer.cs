// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Access;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>The stored objects of staff record files in private S3 storage.</summary>
public sealed class StaffFileTransfer : IStaffFileTransfer
{
    /// <summary>How long the check of a stored staff file may take.</summary>
    public static readonly TimeSpan StaffFileCheckLimit = TimeSpan.FromSeconds(3);

    private readonly IStorageObjectStore _objectStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly TimeProvider _time;
    private readonly StorageTransfer _transfer;

    /// <summary>Initializes a new <see cref="StaffFileTransfer"/>.</summary>
    public StaffFileTransfer(
        IStorageObjectStore objectStore,
        IMemberDirectoryReader memberDirectory,
        TimeProvider time,
        IStoredObjectClient? inspector,
        StorageQuota quota,
        IStorageLinkIssuer? links = null)
    {
        ArgumentNullException.ThrowIfNull(objectStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(quota);

        _objectStore = objectStore;
        _memberDirectory = memberDirectory;
        _time = time;
        _transfer = new StorageTransfer(objectStore, time, inspector, quota, links);
    }

    /// <inheritdoc />
    public async Task<RequestObjectUploadLinkOutcome> RequestStaffFileUploadLinkAsync(
        RequestContext context,
        string contentType,
        long sizeBytes,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Unauthorized };
        }

        if (!StorageDomainPolicy.TryValidateUploadRequest(
            StorageObjectPurpose.StaffRecordFile,
            StorageDomainPolicy.StaffFileObjectName,
            contentType,
            sizeBytes,
            out string fileName,
            out string storedType))
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Invalid };
        }

        MemberRecord? caller = await CallerAccess
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Forbidden };
        }

        RequestObjectUploadTicketCommand command = new()
        {
            Purpose = StorageObjectPurpose.StaffRecordFile,
            OriginalFileName = fileName,
            ContentType = storedType,
            SizeBytes = sizeBytes,
        };
        StorageTransfer.PreparedUpload prepared = await _transfer
            .PrepareAsync(context, command, fileName, storedType, roomId: null, ct)
            .ConfigureAwait(false);
        return await _transfer.IssueUploadLinkAsync(context, prepared, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpStatus> VerifyStaffFileUploadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        (OpStatus callerStatus, MemberRecord? _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return callerStatus;
        }

        StorageObjectRecord? pending = await _transfer.FindOwnPendingAsync(context, objectId, ct).ConfigureAwait(false);
        if (pending is null || pending.Purpose != StorageObjectPurpose.StaffRecordFile)
        {
            return OpStatus.NotFound;
        }

        // No scan is filed that nobody looked at.
        if (!_transfer.CanVerify)
        {
            return OpStatus.Unavailable;
        }

        // Shorter than the handler's limit, over the check and the deletion after a mismatch together: a silent store
        // gets an answer, the object stays pending and the completion can be sent again.
        using CancellationTokenSource limit = new(StaffFileCheckLimit, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        try
        {
            return await _transfer.VerifyStoredObjectAsync(context, pending, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return OpStatus.Unavailable;
        }
    }

    /// <inheritdoc />
    public async Task<RequestObjectDownloadLinkOutcome> IssueStaffFileLinkAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        (OpStatus callerStatus, MemberRecord? _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return new RequestObjectDownloadLinkOutcome { Status = callerStatus };
        }

        StorageObjectRecord? record = await _objectStore
            .GetObjectAsync(context.OrganizationId, objectId, ct)
            .ConfigureAwait(false);
        if (record is null || record.Status != StorageObjectStatus.Committed || record.Purpose != StorageObjectPurpose.StaffRecordFile)
        {
            return new RequestObjectDownloadLinkOutcome { Status = OpStatus.NotFound };
        }

        return await _transfer.IssueDownloadLinkAsync(context, record, ct).ConfigureAwait(false);
    }
}
