// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;

namespace Nx.Abstractions.Persistence.Storage;

/// <summary>What a page of the file library is asked for. A missing bound is empty, zero or null.</summary>
public sealed record LibraryListFilter
{
    /// <summary>Order of the list.</summary>
    public LibrarySort Sort { get; init; } = LibrarySort.Newest;

    /// <summary>Kind of place.</summary>
    public LibraryPlace Place { get; init; }

    /// <summary>Kind of file.</summary>
    public LibraryFileKind Kind { get; init; }

    /// <summary>Only files this member sent.</summary>
    public Guid SenderId { get; init; }

    /// <summary>Only this room.</summary>
    public Guid RoomId { get; init; }

    /// <summary>Only this customer conversation; with it no room, sender or contact.</summary>
    public Guid ConversationId { get; init; }

    /// <summary>Only what this contact sent in direct conversations; with it no room, sender or conversation.</summary>
    public Guid SenderContactId { get; init; }

    /// <summary>Stored at or after.</summary>
    public DateTimeOffset? FromUtc { get; init; }

    /// <summary>Stored before.</summary>
    public DateTimeOffset? ToUtc { get; init; }

    /// <summary>At least this many bytes.</summary>
    public long MinSizeBytes { get; init; }

    /// <summary>The last file of the page before; empty for the first page.</summary>
    public Guid AfterObjectId { get; init; }

    /// <summary>Its size, when the list is ordered by size.</summary>
    public long AfterSizeBytes { get; init; }

    /// <summary>Most rows to return.</summary>
    public int Limit { get; init; }
}

/// <summary>One file of the library.</summary>
public sealed record LibraryFileRow
{
    /// <summary>Stored object.</summary>
    public required Guid ObjectId { get; init; }

    /// <summary>Message that holds it, or empty.</summary>
    public Guid MessageId { get; init; }

    /// <summary>Kind of place.</summary>
    public required LibraryPlace Place { get; init; }

    /// <summary>Kind of file.</summary>
    public required LibraryFileKind Kind { get; init; }

    /// <summary>Room or customer conversation, or empty.</summary>
    public Guid PlaceId { get; init; }

    /// <summary>Name of the place (never logged).</summary>
    public string PlaceName { get; init; } = string.Empty;

    /// <summary>The place is a private channel.</summary>
    public bool PlaceIsPrivate { get; init; }

    /// <summary>The channel is archived.</summary>
    public bool PlaceIsArchived { get; init; }

    /// <summary>The channel is deleted.</summary>
    public bool PlaceIsDeleted { get; init; }

    /// <summary>Member who sent it, or empty.</summary>
    public Guid SenderId { get; init; }

    /// <summary>Name of the sender (never logged).</summary>
    public string SenderName { get; init; } = string.Empty;

    /// <summary>The sender was erased.</summary>
    public bool SenderIsErased { get; init; }

    /// <summary>A customer sent it.</summary>
    public bool SenderIsCustomer { get; init; }

    /// <summary>A member of a customer group chat sent it, who is not named here.</summary>
    public bool SenderIsGroupMember { get; init; }

    /// <summary>Kind of the room as it is now, or <see langword="null"/> when there is no room of a known kind.</summary>
    public RoomKind? RoomKind { get; init; }

    /// <summary>What the file was stored for.</summary>
    public required StorageObjectPurpose Purpose { get; init; }

    /// <summary>The library may give a link to it.</summary>
    public bool MayOpen { get; init; }

    /// <summary>When the file was stored.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>Size of the file.</summary>
    public required long SizeBytes { get; init; }

    /// <summary>Declared width in pixels, or 0.</summary>
    public int Width { get; init; }

    /// <summary>Declared height in pixels, or 0.</summary>
    public int Height { get; init; }

    /// <summary>Declared content type.</summary>
    public required string ContentType { get; init; }

    /// <summary>Name of the file (never logged or audited); empty where none is shown.</summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>The message also has text.</summary>
    public bool HasText { get; init; }

    /// <summary>Another stored row holds the same file.</summary>
    public bool IsAlsoElsewhere { get; init; }

    /// <summary>The type's name only: the names in a row are personal.</summary>
    public override string ToString() => nameof(LibraryFileRow);
}

/// <summary>What a link to one file is made from.</summary>
public sealed record LibrarySource
{
    /// <summary>Stored object.</summary>
    public required StorageObjectId ObjectId { get; init; }

    /// <summary>Kind of place.</summary>
    public required LibraryPlace Place { get; init; }

    /// <summary>Message that holds it, or empty.</summary>
    public Guid MessageId { get; init; }

    /// <summary>Room or customer conversation, or empty.</summary>
    public Guid PlaceId { get; init; }

    /// <summary>Member who sent it, or empty.</summary>
    public Guid SenderId { get; init; }

    /// <summary>The room forbids sharing.</summary>
    public bool SharingBlocked { get; init; }

    /// <summary>Kind of the room as it is now, or <see langword="null"/> when there is no room of a known kind.</summary>
    public RoomKind? RoomKind { get; init; }

    /// <summary>What the file was stored for.</summary>
    public required StorageObjectPurpose Purpose { get; init; }

    /// <summary>Name of the group chat member who sent it (never logged), or empty.</summary>
    public string GroupMemberName { get; init; } = string.Empty;

    /// <summary>Key in the object store (never logged).</summary>
    public required string ObjectKey { get; init; }

    /// <summary>Declared content type.</summary>
    public required string ContentType { get; init; }

    /// <summary>Size of the file.</summary>
    public required long SizeBytes { get; init; }

    /// <summary>Name of the file (never logged or audited).</summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>The type's name only: the key and the file name stay out of logs.</summary>
    public override string ToString() => nameof(LibrarySource);
}

/// <summary>Files of one kind of place and one kind of file.</summary>
public sealed record LibraryTotal(LibraryPlace Place, LibraryFileKind Kind, long Count, long SizeBytes);

/// <summary>Files of one sender.</summary>
public sealed record LibrarySenderSum(
    Guid SenderId,
    string Name,
    bool IsErased,
    bool IsCustomer,
    bool IsGroupMember,
    long Count,
    long SizeBytes);

/// <summary>Files of one channel or customer conversation, or of all 1-1 rooms together.</summary>
public sealed record LibraryPlaceSum(
    Guid PlaceId,
    LibraryPlace Place,
    string Name,
    bool IsPrivate,
    bool IsArchived,
    bool IsDeleted,
    long Count,
    long SizeBytes);

/// <summary>The figures of the file library.</summary>
public sealed record LibraryFigures(
    IReadOnlyList<LibraryTotal> Totals,
    IReadOnlyList<LibrarySenderSum> Senders,
    IReadOnlyList<LibraryPlaceSum> Places);

/// <summary>
/// Organization-isolated persistence port of the file library: the committed files of the organization, without those of
/// recalled, expired or cleared messages.
/// </summary>
public interface IFileLibraryStore
{
    /// <summary>
    /// Reads a page and writes the audit row that <paramref name="audit"/> builds from it, in one transaction. Returns
    /// <see langword="null"/> and writes nothing when the cursor names no file of the organization.
    /// </summary>
    Task<IReadOnlyList<LibraryFileRow>?> ListAsync(
        OrganizationId organizationId,
        LibraryListFilter filter,
        DateTimeOffset nowUtc,
        Func<IReadOnlyList<LibraryFileRow>, AuditLogEntry> audit,
        CancellationToken ct = default);

    /// <summary>
    /// Reads the files of <paramref name="objectIds"/> that are in the library and writes the audit rows
    /// <paramref name="audit"/> decides on for them, in one transaction.
    /// </summary>
    Task<IReadOnlyList<LibrarySource>> ReadForLinksAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> objectIds,
        DateTimeOffset nowUtc,
        Func<IReadOnlyList<LibrarySource>, IReadOnlyList<AuditLogEntry>> audit,
        CancellationToken ct = default);

    /// <summary>Reads the figures with the <paramref name="senders"/> and <paramref name="places"/> that hold the most bytes.</summary>
    Task<LibraryFigures> GetFiguresAsync(
        OrganizationId organizationId,
        DateTimeOffset nowUtc,
        int senders,
        int places,
        CancellationToken ct = default);

    /// <summary>Writes one audit row.</summary>
    Task RecordAsync(OrganizationId organizationId, AuditLogEntry audit, CancellationToken ct = default);
}
