// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Storage;

/// <summary>What a page of the picture library is asked for. A missing bound is empty, zero or null.</summary>
public sealed record PictureListFilter
{
    /// <summary>Order of the list.</summary>
    public PictureSort Sort { get; init; } = PictureSort.Newest;

    /// <summary>Kind of room.</summary>
    public PicturePlace Place { get; init; }

    /// <summary>Only this sender.</summary>
    public Guid SenderId { get; init; }

    /// <summary>Only this room.</summary>
    public Guid RoomId { get; init; }

    /// <summary>Sent at or after.</summary>
    public DateTimeOffset? FromUtc { get; init; }

    /// <summary>Sent before.</summary>
    public DateTimeOffset? ToUtc { get; init; }

    /// <summary>At least this many bytes.</summary>
    public long MinSizeBytes { get; init; }

    /// <summary>The last message of the page before; empty for the first page.</summary>
    public Guid AfterMessageId { get; init; }

    /// <summary>Its size, when the list is ordered by size.</summary>
    public long AfterSizeBytes { get; init; }

    /// <summary>Most rows to return.</summary>
    public int Limit { get; init; }
}

/// <summary>One picture of the library.</summary>
public sealed record PictureRow
{
    /// <summary>Message that holds the picture.</summary>
    public required Guid MessageId { get; init; }

    /// <summary>Stored object.</summary>
    public required Guid ObjectId { get; init; }

    /// <summary>Room it was sent in.</summary>
    public required Guid RoomId { get; init; }

    /// <summary>Kind of that room.</summary>
    public required PicturePlace Place { get; init; }

    /// <summary>Channel name, or the other person of a 1-1 conversation (never logged).</summary>
    public required string PlaceName { get; init; }

    /// <summary>The channel is archived.</summary>
    public bool PlaceIsArchived { get; init; }

    /// <summary>The channel is deleted.</summary>
    public bool PlaceIsDeleted { get; init; }

    /// <summary>Member who sent it.</summary>
    public required Guid SenderId { get; init; }

    /// <summary>Display name of the sender (never logged).</summary>
    public required string SenderName { get; init; }

    /// <summary>The sender was erased.</summary>
    public bool SenderIsErased { get; init; }

    /// <summary>When it was sent.</summary>
    public required DateTimeOffset SentAtUtc { get; init; }

    /// <summary>Size of the picture.</summary>
    public required long SizeBytes { get; init; }

    /// <summary>Width in pixels, or 0.</summary>
    public int Width { get; init; }

    /// <summary>Height in pixels, or 0.</summary>
    public int Height { get; init; }

    /// <summary>Image content type.</summary>
    public required string ContentType { get; init; }

    /// <summary>The message also has text.</summary>
    public bool HasText { get; init; }

    /// <summary>Another stored row holds the same file.</summary>
    public bool IsAlsoElsewhere { get; init; }
}

/// <summary>What a link to one picture is made from.</summary>
public sealed record PictureSource
{
    /// <summary>Message that holds the picture.</summary>
    public required Guid MessageId { get; init; }

    /// <summary>Room it was sent in.</summary>
    public required Guid RoomId { get; init; }

    /// <summary>Member who sent it.</summary>
    public required Guid SenderId { get; init; }

    /// <summary>The room forbids sharing.</summary>
    public bool SharingBlocked { get; init; }

    /// <summary>Stored object.</summary>
    public required StorageObjectId ObjectId { get; init; }

    /// <summary>Key in the object store (never logged).</summary>
    public required string ObjectKey { get; init; }

    /// <summary>Image content type.</summary>
    public required string ContentType { get; init; }

    /// <summary>Size of the picture.</summary>
    public required long SizeBytes { get; init; }

    /// <summary>Name the sender gave the file (never logged or audited).</summary>
    public required string FileName { get; init; }
}

/// <summary>Pictures of one kind of room, each file counted once.</summary>
public readonly record struct PictureTotal(long Count, long SizeBytes);

/// <summary>Pictures of one sender.</summary>
public sealed record PictureSenderSum(Guid MemberId, string Name, bool IsErased, long Count, long SizeBytes);

/// <summary>Pictures of one room.</summary>
public sealed record PicturePlaceSum(
    Guid RoomId,
    PicturePlace Place,
    string Name,
    string OtherName,
    bool IsArchived,
    bool IsDeleted,
    long Count,
    long SizeBytes);

/// <summary>The figures of the picture library.</summary>
public sealed record PictureFigures(
    PictureTotal Channels,
    PictureTotal Direct,
    IReadOnlyList<PictureSenderSum> Senders,
    IReadOnlyList<PicturePlaceSum> Places);

/// <summary>
/// Organization-isolated persistence port of the picture library: the committed pictures members sent that are neither
/// recalled, expired nor cleared for everyone.
/// </summary>
public interface IPictureLibraryStore
{
    /// <summary>
    /// Reads a page and writes the audit row that <paramref name="audit"/> builds from it, in one transaction. Returns
    /// <see langword="null"/> and writes nothing when the cursor names no message of the organization.
    /// </summary>
    Task<IReadOnlyList<PictureRow>?> ListAsync(
        OrganizationId organizationId,
        PictureListFilter filter,
        DateTimeOffset nowUtc,
        Func<IReadOnlyList<PictureRow>, AuditLogEntry> audit,
        CancellationToken ct = default);

    /// <summary>
    /// Reads the pictures of <paramref name="messageIds"/> that are in the library and writes the audit rows
    /// <paramref name="audit"/> decides on for them, in one transaction.
    /// </summary>
    Task<IReadOnlyList<PictureSource>> ReadForLinksAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> messageIds,
        DateTimeOffset nowUtc,
        Func<IReadOnlyList<PictureSource>, IReadOnlyList<AuditLogEntry>> audit,
        CancellationToken ct = default);

    /// <summary>Reads the figures with the <paramref name="senders"/> and <paramref name="places"/> that hold the most bytes.</summary>
    Task<PictureFigures> GetFiguresAsync(
        OrganizationId organizationId,
        DateTimeOffset nowUtc,
        int senders,
        int places,
        CancellationToken ct = default);

    /// <summary>Writes one audit row.</summary>
    Task RecordAsync(OrganizationId organizationId, AuditLogEntry audit, CancellationToken ct = default);
}
