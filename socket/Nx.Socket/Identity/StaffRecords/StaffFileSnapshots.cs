// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Socket.Identity.StaffRecords;

/// <summary>One file of a staff record.</summary>
public sealed record StaffFile(
    Guid FileId,
    StaffFileKind Kind,
    string Name,
    string ContentType,
    long SizeBytes,
    long CreatedAtUnixMs,
    string UploaderName,
    Guid ContractRowId,
    Guid EventRowId,
    long Version)
{
    /// <summary>The id and kind only: the name is personal data.</summary>
    public override string ToString() => $"{nameof(StaffFile)} {this.FileId} {this.Kind}";
}

/// <summary>The files of a record, and whether the store takes new ones.</summary>
public sealed record StaffFileList(bool StoreEncrypts, IReadOnlyList<StaffFile> Files);

/// <summary>What a member says about a file.</summary>
public sealed record StaffFileEdit(StaffFileKind Kind, string Name, Guid ContractRowId, Guid EventRowId)
{
    /// <summary>The kind only: the name is personal data.</summary>
    public override string ToString() => $"{nameof(StaffFileEdit)} {this.Kind}";
}

/// <summary>An upload link. Not a record: the link is a credential and must not appear in a generated text form.</summary>
/// <param name="status">Operation status.</param>
/// <param name="objectId">The pending object.</param>
/// <param name="url">The signed URL.</param>
/// <param name="contentType">The content type the PUT must declare.</param>
/// <param name="headers">The further signed headers of the PUT.</param>
public sealed class StaffFileUpload(
    OpStatus status,
    Guid objectId,
    string url,
    string contentType,
    IReadOnlyDictionary<string, string> headers)
{
    /// <summary>Gets the operation status.</summary>
    public OpStatus Status { get; } = status;

    /// <summary>Gets the pending object.</summary>
    public Guid ObjectId { get; } = objectId;

    /// <summary>Gets the signed URL.</summary>
    public string Url { get; } = url;

    /// <summary>Gets the content type the PUT must declare.</summary>
    public string ContentType { get; } = contentType;

    /// <summary>Gets the further signed headers of the PUT.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; } = headers;
}

/// <summary>A link to a file. Not a record: the link is a credential.</summary>
/// <param name="status">Operation status.</param>
/// <param name="url">The signed URL.</param>
public sealed class StaffFileLink(OpStatus status, string url)
{
    /// <summary>Gets the operation status.</summary>
    public OpStatus Status { get; } = status;

    /// <summary>Gets the signed URL.</summary>
    public string Url { get; } = url;
}
