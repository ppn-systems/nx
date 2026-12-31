// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identity.StaffRecords;

namespace Nx.Abstractions.Identity.StaffRecords;

/// <summary>The files of a record as one caller may see them. <c>StoreEncrypts</c> says whether uploads are taken.</summary>
public sealed record StaffFileListOutcome(OpStatus Status, bool StoreEncrypts, IReadOnlyList<StaffFileRow> Files)
{
    /// <summary>A refusal with nothing in it.</summary>
    public static StaffFileListOutcome Refused(OpStatus status) => new(status, false, []);

    /// <summary>Counts only: names are personal data.</summary>
    public override string ToString() => $"{nameof(StaffFileListOutcome)} {this.Status} {this.Files.Count}";
}

/// <summary>A completed upload, or an uploaded object with what is said about it, as a member sent it.</summary>
public sealed record StaffFileCompletion(
    Guid RecordId,
    Guid ObjectId,
    StaffFileKind Kind,
    string Name,
    Guid ContractRowId,
    Guid EventRowId)
{
    /// <summary>Ids and kind only: the name is personal data.</summary>
    public override string ToString() => $"{nameof(StaffFileCompletion)} {this.RecordId} {this.Kind}";
}

/// <summary>A change of name, kind and link of the version the caller read.</summary>
public sealed record StaffFileChangeCommand(
    Guid FileId,
    long Version,
    StaffFileKind Kind,
    string Name,
    Guid ContractRowId,
    Guid EventRowId)
{
    /// <summary>Ids and kind only: the name is personal data.</summary>
    public override string ToString() => $"{nameof(StaffFileChangeCommand)} {this.FileId} {this.Kind}";
}

/// <summary>A link to open or download a file. The link is a credential.</summary>
public sealed record StaffFileLinkOutcome(OpStatus Status, string Url)
{
    /// <summary>A refusal with no link.</summary>
    public static StaffFileLinkOutcome Refused(OpStatus status) => new(status, string.Empty);

    /// <summary>The status only.</summary>
    public override string ToString() => $"{nameof(StaffFileLinkOutcome)} {this.Status}";
}

/// <summary>
/// The files of staff records. Listing takes <c>staff.record.read</c>; adding, changing and deleting take <c>manage</c> too;
/// opening and downloading take <c>reveal</c> beside read, for every kind.
/// </summary>
public interface IStaffFileService
{
    /// <summary>Lists the files of a record, newest first.</summary>
    Task<StaffFileListOutcome> ListAsync(RequestContext context, Guid recordId, CancellationToken ct = default);

    /// <summary>Gives a link to upload one file of a record.</summary>
    Task<RequestObjectUploadLinkOutcome> RequestUploadAsync(
        RequestContext context,
        Guid recordId,
        string contentType,
        long sizeBytes,
        CancellationToken ct = default);

    /// <summary>Makes an uploaded object a file of the record; a second time answers with the same file.</summary>
    Task<(OpStatus Status, Guid FileId)> CompleteUploadAsync(
        RequestContext context,
        StaffFileCompletion completion,
        CancellationToken ct = default);

    /// <summary>Records that the caller opens a file and gives the link.</summary>
    Task<StaffFileLinkOutcome> OpenAsync(RequestContext context, Guid fileId, CancellationToken ct = default);

    /// <summary>Records that the caller downloads a file and gives the link.</summary>
    Task<StaffFileLinkOutcome> DownloadAsync(RequestContext context, Guid fileId, CancellationToken ct = default);

    /// <summary>Changes name, kind and link, never the contents.</summary>
    Task<OpStatus> ChangeAsync(RequestContext context, StaffFileChangeCommand command, CancellationToken ct = default);

    /// <summary>Deletes a file; <see cref="OpStatus.Conflict"/> under legal hold.</summary>
    Task<OpStatus> DeleteAsync(RequestContext context, Guid fileId, CancellationToken ct = default);
}
