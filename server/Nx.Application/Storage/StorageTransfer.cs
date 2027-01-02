// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>
/// The steps of a stored object that <see cref="StorageService"/> and <see cref="StaffFileTransfer"/> share. It decides no
/// right: its caller has.
/// </summary>
internal sealed class StorageTransfer
{
    private readonly IStorageObjectStore _objectStore;
    private readonly TimeProvider _time;
    private readonly IStoredObjectClient? _inspector;
    private readonly StorageQuota _quota;
    private readonly IStorageLinkIssuer? _links;

    public StorageTransfer(
        IStorageObjectStore objectStore,
        TimeProvider time,
        IStoredObjectClient? inspector,
        StorageQuota quota,
        IStorageLinkIssuer? links)
    {
        _objectStore = objectStore;
        _time = time;
        _inspector = inspector;
        _quota = quota;
        _links = links;
    }

    /// <summary>Whether stored bytes can be checked at all.</summary>
    public bool CanVerify => _inspector is not null;

    /// <summary>
    /// Admits an upload that its caller has authorized and validated, and builds its pending row and ticket. Nothing is
    /// written yet.
    /// </summary>
    public async Task<PreparedUpload> PrepareAsync(
        RequestContext context,
        RequestObjectUploadTicketCommand command,
        string fileName,
        string contentType,
        RoomId? roomId,
        CancellationToken ct)
    {
        // Profile, room and organization pictures are never refused; they count towards the use all the same. Conflict is the storage-full
        // answer of this request and nothing else here returns it.
        StorageAdmission? admission = null;
        if (command.Purpose is not (StorageObjectPurpose.UserAvatar or StorageObjectPurpose.RoomAvatar or StorageObjectPurpose.OrganizationLogo))
        {
            admission = await _quota
                .TryAdmitAsync(context.OrganizationId, context.MemberId, command.SizeBytes, ct)
                .ConfigureAwait(false);
            if (admission is null)
            {
                return PreparedUpload.Refused(OpStatus.Conflict);
            }
        }

        DateTimeOffset now = _time.GetUtcNow();
        StorageObjectId objectId = StorageObjectId.NewVersion7();
        string objectKey = StorageDomainPolicy.BuildObjectKey(context.OrganizationId, command.Purpose, objectId);
        DateTimeOffset expiresAt = now.Add(StorageDomainPolicy.TicketLifetime);

        StorageObjectRecord record = new()
        {
            OrganizationId = context.OrganizationId,
            Id = objectId,
            UploaderId = context.MemberId,
            RoomId = roomId,
            Purpose = command.Purpose,
            ObjectKey = objectKey,
            OriginalFileName = fileName,
            ContentType = contentType,
            SizeBytes = command.SizeBytes,
            ImageWidth = Math.Max(0, command.ImageWidth),
            ImageHeight = Math.Max(0, command.ImageHeight),
            Status = StorageObjectStatus.Pending,
            CreatedAt = now,
        };

        StoragePresignTicket ticket = new()
        {
            Method = StoragePresignMethod.Put,
            OrganizationId = context.OrganizationId,
            ObjectId = objectId,
            ObjectKey = objectKey,
            ContentType = contentType,
            SizeBytes = command.SizeBytes,
            ExpiresAtUnixMs = expiresAt.ToUnixTimeMilliseconds(),
        };

        return new PreparedUpload(OpStatus.Ok, record, ticket, admission);
    }

    /// <summary>Writes the pending row of a prepared upload and counts it towards the use.</summary>
    public async Task CreatePendingAsync(RequestContext context, PreparedUpload prepared, CancellationToken ct)
    {
        try
        {
            await _objectStore.CreatePendingObjectAsync(context.OrganizationId, prepared.Record!, ct).ConfigureAwait(false);
        }
        catch
        {
            prepared.Admission?.Release();
            throw;
        }

        prepared.Admission?.Record();
    }

    /// <summary>
    /// The link and only then the pending row of a prepared upload, so that a link that cannot be had leaves nothing
    /// behind. A refused upload keeps its answer.
    /// </summary>
    public async Task<RequestObjectUploadLinkOutcome> IssueUploadLinkAsync(
        RequestContext context,
        PreparedUpload prepared,
        CancellationToken ct)
    {
        if (prepared.Record is not { } record)
        {
            return new RequestObjectUploadLinkOutcome { Status = prepared.Status };
        }

        StorageLink? link = null;
        try
        {
            link = _links is null ? null : await _links.IssueAsync(prepared.Ticket!, ct).ConfigureAwait(false);
        }
        finally
        {
            if (link is null)
            {
                prepared.Admission?.Release();
            }
        }

        if (link is null)
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Unavailable };
        }

        await this.CreatePendingAsync(context, prepared, ct).ConfigureAwait(false);

        return new RequestObjectUploadLinkOutcome
        {
            Status = OpStatus.Ok,
            ObjectId = record.Id,
            Link = link,
            ContentType = record.ContentType,
        };
    }

    /// <summary>
    /// The caller's own pending upload that can still be completed, or <see langword="null"/>. One older than the sweep
    /// retention is abandoned: the sweeper may already be removing it.
    /// </summary>
    public async Task<StorageObjectRecord?> FindOwnPendingAsync(RequestContext context, StorageObjectId objectId, CancellationToken ct)
    {
        StorageObjectRecord? pending = await _objectStore
            .GetObjectAsync(context.OrganizationId, objectId, ct)
            .ConfigureAwait(false);
        return pending is null
            || pending.Status != StorageObjectStatus.Pending
            || pending.UploaderId != context.MemberId
            || _time.GetUtcNow() - pending.CreatedAt >= StorageDomainPolicy.PendingUploadRetention
            ? null
            : pending;
    }

    /// <summary>
    /// Verifies the bytes behind a pending row before it is committed: the object must exist and match the declared
    /// size and normalized content type. A mismatch deletes the object; the row stays pending for the sweeper.
    /// </summary>
    public async Task<OpStatus> VerifyStoredObjectAsync(RequestContext context, StorageObjectRecord record, CancellationToken ct)
    {
        StorageObjectId objectId = record.Id;
        StoredObjectProbe probe = await _inspector!
            .ProbeAsync(context.OrganizationId, objectId, record.ObjectKey, ct)
            .ConfigureAwait(false);
        if (probe.Status == StoredObjectProbeStatus.Missing)
        {
            return OpStatus.NotFound;
        }

        if (probe.Status != StoredObjectProbeStatus.Found)
        {
            return OpStatus.Unavailable;
        }

        string storedType = StorageDomainPolicy.TryNormalizeContentType(probe.ContentType, out string normalized)
            ? normalized
            : string.Empty;
        if (probe.SizeBytes != record.SizeBytes
            || !string.Equals(storedType, record.ContentType, StringComparison.Ordinal))
        {
            _ = await _inspector
                .DeleteAsync(context.OrganizationId, objectId, record.ObjectKey, ct)
                .ConfigureAwait(false);
            return OpStatus.Invalid;
        }

        return OpStatus.Ok;
    }

    /// <summary>The finished download link of an object the caller may read.</summary>
    public async Task<RequestObjectDownloadLinkOutcome> IssueDownloadLinkAsync(
        RequestContext context,
        StorageObjectRecord record,
        CancellationToken ct)
    {
        StorageLink? link = _links is null
            ? null
            : await _links.IssueAsync(this.DownloadTicket(context, record), ct).ConfigureAwait(false);

        return link is null
            ? new RequestObjectDownloadLinkOutcome { Status = OpStatus.Unavailable }
            : new RequestObjectDownloadLinkOutcome { Status = OpStatus.Ok, Link = link };
    }

    /// <summary>The ticket that reads <paramref name="record"/>.</summary>
    public StoragePresignTicket DownloadTicket(RequestContext context, StorageObjectRecord record)
        => new()
        {
            Method = StoragePresignMethod.Get,
            OrganizationId = context.OrganizationId,
            ObjectId = record.Id,
            ObjectKey = record.ObjectKey,
            ContentType = record.ContentType,
            SizeBytes = record.SizeBytes,
            ExpiresAtUnixMs = _time.GetUtcNow().Add(StorageDomainPolicy.TicketLifetime).ToUnixTimeMilliseconds(),
        };

    /// <summary>An upload that passed its checks, or the answer that refuses it.</summary>
    public sealed record PreparedUpload(OpStatus Status, StorageObjectRecord? Record, StoragePresignTicket? Ticket, StorageAdmission? Admission)
    {
        public static PreparedUpload Refused(OpStatus status) => new(status, null, null, null);
    }
}
