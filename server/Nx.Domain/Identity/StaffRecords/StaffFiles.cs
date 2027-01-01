// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Domain.Identity.StaffRecords;

/// <summary>One file of a staff record. The id is the file's own; the object's id stays on the server.</summary>
public sealed record StaffRecordFile
{
    /// <summary>File id.</summary>
    public required Guid Id { get; init; }

    /// <summary>The record.</summary>
    public required Guid RecordId { get; init; }

    /// <summary>The storage object that holds the bytes.</summary>
    public required Guid ObjectId { get; init; }

    /// <summary>Kind.</summary>
    public required StaffFileKind Kind { get; init; }

    /// <summary>Name; empty for the two ID card kinds.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Contract row the file belongs to.</summary>
    public Guid? ContractRowId { get; init; }

    /// <summary>Event the file belongs to.</summary>
    public Guid? EventRowId { get; init; }

    /// <summary>Who added it.</summary>
    public required Guid UploaderId { get; init; }

    /// <summary>When it was added.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Version of the file.</summary>
    public long Version { get; init; } = 1;

    /// <summary>Ids and kind only: the name is personal data.</summary>
    public override string ToString() => $"{nameof(StaffRecordFile)} {this.Id} {this.Kind}";
}

/// <summary>A file as the list shows it: the row, with type and size of its object and the uploader's name.</summary>
public sealed record StaffFileRow(StaffRecordFile File, string ContentType, long SizeBytes, string UploaderName)
{
    /// <summary>Ids and kind only.</summary>
    public override string ToString() => this.File.ToString();
}

/// <summary>What a member says about a file.</summary>
public sealed record StaffFileDetails(StaffFileKind Kind, string Name, Guid? ContractRowId, Guid? EventRowId)
{
    /// <summary>The kind only: the name is personal data.</summary>
    public override string ToString() => $"{nameof(StaffFileDetails)} {this.Kind}";
}

/// <summary>Rules of the files of staff records.</summary>
public static class StaffFilePolicy
{
    /// <summary>Whether the file has no name, for anybody.</summary>
    public static bool IsIdCard(StaffFileKind kind) => kind is StaffFileKind.IdCardFront or StaffFileKind.IdCardBack;

    /// <summary>Whether a file of this kind ends "made by mistake" for good.</summary>
    public static bool EndsRemovalAsMistake(StaffFileKind kind) => kind is StaffFileKind.Contract or StaffFileKind.Decision;

    /// <summary>
    /// Checks what a member says about a file: a defined kind, at most one link, and a name. An ID card drops a name that
    /// is sent; every other kind needs one.
    /// </summary>
    public static bool TryNormalize(
        StaffFileKind kind,
        string? name,
        Guid contractRowId,
        Guid eventRowId,
        out StaffFileDetails details)
    {
        details = new StaffFileDetails(kind, string.Empty, null, null);
        if (kind == StaffFileKind.NotGiven || !Enum.IsDefined(kind) || (contractRowId != Guid.Empty && eventRowId != Guid.Empty))
        {
            return false;
        }

        string normalized = string.Empty;
        if (!IsIdCard(kind)
            && (!StaffRecordPolicy.TryNormalizeText(name, StaffFileLimits.MaxName, multiline: false, out normalized) || normalized.Length == 0))
        {
            return false;
        }

        details = new StaffFileDetails(
            kind,
            normalized,
            contractRowId == Guid.Empty ? null : contractRowId,
            eventRowId == Guid.Empty ? null : eventRowId);
        return true;
    }
}
