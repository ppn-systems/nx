// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Application.Identity.StaffRecords;

/// <summary>
/// The files of staff records. The permission nodes alone decide. No file is taken in unless the operator stated that the
/// store encrypts what it keeps; everything else works without that statement.
/// </summary>
public sealed class StaffFileService : IStaffFileService
{
    private readonly IStaffFileStore _files;
    private readonly IStaffFileTransfer _storage;
    private readonly bool _storeEncrypts;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="StaffFileService"/>.</summary>
    public StaffFileService(IStaffFileStore files, IStaffFileTransfer storage, bool storeEncrypts, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(time);

        _files = files;
        _storage = storage;
        _storeEncrypts = storeEncrypts;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<StaffFileListOutcome> ListAsync(RequestContext context, Guid recordId, CancellationToken ct = default)
    {
        if (!MayRead(context))
        {
            return StaffFileListOutcome.Refused(OpStatus.Forbidden);
        }

        IReadOnlyList<StaffFileRow>? rows = await _files.ListAsync(context.OrganizationId, recordId, ct).ConfigureAwait(false);
        if (rows is null)
        {
            return StaffFileListOutcome.Refused(OpStatus.NotFound);
        }

        // A name can say what a paper is about: who may only see records learns that a file is there, not what it is called
        // or who added it.
        if (!MayManage(context) && !MayReveal(context))
        {
            rows = [.. rows.Select(static row => row with { File = row.File with { Name = string.Empty }, UploaderName = string.Empty })];
        }

        return new StaffFileListOutcome(OpStatus.Ok, _storeEncrypts, rows);
    }

    /// <inheritdoc />
    public async Task<RequestObjectUploadLinkOutcome> RequestUploadAsync(
        RequestContext context,
        Guid recordId,
        string contentType,
        long sizeBytes,
        CancellationToken ct = default)
    {
        if (!MayManage(context))
        {
            return Refused(OpStatus.Forbidden);
        }

        // Before any row, ticket or use of the storage limit.
        if (!_storeEncrypts)
        {
            return Refused(OpStatus.Unavailable);
        }

        int? count = await _files.CountAsync(context.OrganizationId, recordId, ct).ConfigureAwait(false);
        if (count is null)
        {
            return Refused(OpStatus.NotFound);
        }

        return count >= StaffFileLimits.MaxFilesPerRecord
            ? Refused(OpStatus.Invalid)
            : await _storage.RequestStaffFileUploadLinkAsync(context, contentType, sizeBytes, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid FileId)> CompleteUploadAsync(
        RequestContext context,
        StaffFileCompletion completion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(completion);
        if (!MayManage(context))
        {
            return (OpStatus.Forbidden, Guid.Empty);
        }

        if (!StaffFilePolicy.TryNormalize(
            completion.Kind,
            completion.Name,
            completion.ContractRowId,
            completion.EventRowId,
            out StaffFileDetails details))
        {
            return (OpStatus.Invalid, Guid.Empty);
        }

        if (await this.FindCompletedAsync(context, completion, ct).ConfigureAwait(false) is { } done)
        {
            return done;
        }

        StorageObjectId objectId = new(completion.ObjectId);
        OpStatus verified = await _storage.VerifyStaffFileUploadAsync(context, objectId, ct).ConfigureAwait(false);
        if (verified != OpStatus.Ok)
        {
            // Not pending any more may mean that the same completion, sent twice, has just been carried out.
            return verified == OpStatus.NotFound
                && await this.FindCompletedAsync(context, completion, ct).ConfigureAwait(false) is { } meanwhile
                    ? meanwhile
                    : (verified, Guid.Empty);
        }

        DateTimeOffset now = _time.GetUtcNow();
        StaffRecordFile file = new()
        {
            Id = Guid.CreateVersion7(),
            RecordId = completion.RecordId,
            ObjectId = completion.ObjectId,
            Kind = details.Kind,
            Name = details.Name,
            ContractRowId = details.ContractRowId,
            EventRowId = details.EventRowId,
            UploaderId = context.MemberId.Value,
            CreatedAt = now,
        };

        return await _files
            .AddAsync(
                context.OrganizationId,
                file,
                Audit(context, AuditAction.StaffFileAdded, file.RecordId, AuditDetail.StaffFile(file.Id, file.Kind), now),
                ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<StaffFileLinkOutcome> OpenAsync(RequestContext context, Guid fileId, CancellationToken ct = default)
        => this.HandOutAsync(context, fileId, AuditAction.StaffFileOpened, ct);

    /// <inheritdoc />
    public Task<StaffFileLinkOutcome> DownloadAsync(RequestContext context, Guid fileId, CancellationToken ct = default)
        => this.HandOutAsync(context, fileId, AuditAction.StaffFileDownloaded, ct);

    /// <inheritdoc />
    public async Task<OpStatus> ChangeAsync(RequestContext context, StaffFileChangeCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!MayManage(context))
        {
            return OpStatus.Forbidden;
        }

        if (!StaffFilePolicy.TryNormalize(
            command.Kind,
            command.Name,
            command.ContractRowId,
            command.EventRowId,
            out StaffFileDetails details))
        {
            return OpStatus.Invalid;
        }

        DateTimeOffset now = _time.GetUtcNow();
        return await _files
            .ChangeAsync(
                context.OrganizationId,
                command.FileId,
                command.Version,
                details,
                before => Audit(
                    context,
                    AuditAction.StaffFileChanged,
                    before.RecordId,
                    AuditDetail.StaffFileChanged(before.Id, ChangedFields(before, details), before.Kind, details.Kind),
                    now),
                ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteAsync(RequestContext context, Guid fileId, CancellationToken ct = default)
    {
        if (!MayManage(context))
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset now = _time.GetUtcNow();
        return await _files
            .DeleteAsync(
                context.OrganizationId,
                fileId,
                file => Audit(context, AuditAction.StaffFileDeleted, file.RecordId, AuditDetail.StaffFile(file.Id, file.Kind), now),
                now,
                ct)
            .ConfigureAwait(false);
    }

    private static List<string> ChangedFields(StaffRecordFile before, StaffFileDetails after)
    {
        List<string> fields = [];
        if (before.Name != after.Name)
        {
            fields.Add("name");
        }

        if (before.Kind != after.Kind)
        {
            fields.Add("kind");
        }

        if (before.ContractRowId != after.ContractRowId || before.EventRowId != after.EventRowId)
        {
            fields.Add("link");
        }

        return fields;
    }

    private static RequestObjectUploadLinkOutcome Refused(OpStatus status) => new() { Status = status };

    private static bool MayRead(RequestContext context) => context.Permissions.HasPermission(Permissions.StaffRecordRead);

    // Managing and revealing work only together with reading.
    private static bool MayManage(RequestContext context)
        => MayRead(context) && context.Permissions.HasPermission(Permissions.StaffRecordManage);

    private static bool MayReveal(RequestContext context)
        => MayRead(context) && context.Permissions.HasPermission(Permissions.StaffRecordReveal);

    // The record is the target, never a member, and no name is written.
    private static AuditLogEntry Audit(RequestContext context, AuditAction action, Guid recordId, string detail, DateTimeOffset now)
        => AuditLogEntry.Create(
            context.OrganizationId,
            context.MemberId,
            action,
            now,
            detailJson: detail,
            targetKind: AuditTargetKind.StaffRecord,
            targetId: recordId);

    // A completion that was carried out before: the same member and record get the same file, anybody else nothing.
    private async Task<(OpStatus Status, Guid FileId)?> FindCompletedAsync(
        RequestContext context,
        StaffFileCompletion completion,
        CancellationToken ct)
    {
        StaffRecordFile? file = await _files
            .FindByObjectAsync(context.OrganizationId, completion.ObjectId, ct)
            .ConfigureAwait(false);
        if (file is null)
        {
            return null;
        }

        return file.UploaderId == context.MemberId.Value && file.RecordId == completion.RecordId
            ? (OpStatus.Ok, file.Id)
            : (OpStatus.NotFound, Guid.Empty);
    }

    // Check, get the link, and only then, seeing file and object still there, write the row and answer. No row, no link.
    private async Task<StaffFileLinkOutcome> HandOutAsync(RequestContext context, Guid fileId, AuditAction action, CancellationToken ct)
    {
        if (!MayReveal(context))
        {
            return StaffFileLinkOutcome.Refused(OpStatus.Forbidden);
        }

        StaffRecordFile? file = await _files.FindAsync(context.OrganizationId, fileId, ct).ConfigureAwait(false);
        if (file is null)
        {
            return StaffFileLinkOutcome.Refused(OpStatus.NotFound);
        }

        RequestObjectDownloadLinkOutcome issued = await _storage
            .IssueStaffFileLinkAsync(context, new StorageObjectId(file.ObjectId), ct)
            .ConfigureAwait(false);
        if (issued.Status != OpStatus.Ok || issued.Link is null)
        {
            return StaffFileLinkOutcome.Refused(issued.Status == OpStatus.Ok ? OpStatus.Unavailable : issued.Status);
        }

        OpStatus recorded = await _files
            .RecordAccessAsync(
                context.OrganizationId,
                fileId,
                Audit(context, action, file.RecordId, AuditDetail.StaffFile(file.Id, file.Kind), _time.GetUtcNow()),
                ct)
            .ConfigureAwait(false);

        return recorded == OpStatus.Ok
            ? new StaffFileLinkOutcome(OpStatus.Ok, issued.Link.Url)
            : StaffFileLinkOutcome.Refused(recorded);
    }
}
