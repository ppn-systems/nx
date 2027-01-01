// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;

namespace Nx.Socket.Storage;

/// <summary>What a page is asked for. A missing bound is empty or zero.</summary>
public sealed record LibraryQuery
{
    /// <summary>Order of the list.</summary>
    public LibrarySort Sort { get; init; } = LibrarySort.Newest;

    /// <summary>Kind of place, or any.</summary>
    public LibraryPlace Place { get; init; }

    /// <summary>Kind of file, or any.</summary>
    public LibraryFileKind Kind { get; init; }

    /// <summary>Only files this member sent.</summary>
    public Guid SenderMemberId { get; init; }

    /// <summary>Only this room.</summary>
    public Guid RoomId { get; init; }

    /// <summary>Only this customer conversation.</summary>
    public Guid ConversationId { get; init; }

    /// <summary>Only what this contact sent in direct conversations.</summary>
    public Guid SenderContactId { get; init; }

    /// <summary>Stored at or after.</summary>
    public long FromUnixMs { get; init; }

    /// <summary>Stored before.</summary>
    public long ToUnixMs { get; init; }

    /// <summary>At least this many bytes.</summary>
    public long MinSizeBytes { get; init; }

    /// <summary>The last file of the page before, or <see langword="null"/> for the first page.</summary>
    public LibraryFileSnapshot? After { get; init; }

    /// <summary>Rows asked for; 0 for the usual page.</summary>
    public int Limit { get; init; }
}

/// <summary>One file of the library. <see cref="MessageId"/> is empty for a file that no message holds.</summary>
public sealed record LibraryFileSnapshot(
    Guid ObjectId,
    Guid MessageId,
    LibraryPlace Place,
    LibraryFileKind Kind,
    string PlaceName,
    bool PlaceIsPrivate,
    bool PlaceIsArchived,
    bool PlaceIsDeleted,
    string SenderName,
    bool SenderIsErased,
    bool SenderIsCustomer,
    bool SenderIsGroupMember,
    long CreatedAtUnixMs,
    long SizeBytes,
    int Width,
    int Height,
    string ContentType,
    string FileName,
    bool HasText,
    bool IsAlsoElsewhere,
    bool MayOpen)
{
    /// <summary>The type's name only: what it holds is personal.</summary>
    public override string ToString() => nameof(LibraryFileSnapshot);
}

/// <summary>One page.</summary>
public sealed record LibraryPageSnapshot(OpStatus Status, IReadOnlyList<LibraryFileSnapshot> Items, bool HasMore);

/// <summary>Files of one kind of file, in one of the kinds of place.</summary>
public sealed record LibraryTotalSnapshot(
    LibraryFileKind Kind,
    long Count,
    long SizeBytes);

/// <summary>Files of one sender.</summary>
public sealed record LibrarySenderSnapshot(
    Guid Id,
    string Name,
    bool IsErased,
    bool IsCustomer,
    bool IsGroupMember,
    long Count,
    long SizeBytes)
{
    /// <summary>The type's name only: what it holds is personal.</summary>
    public override string ToString() => nameof(LibrarySenderSnapshot);
}

/// <summary>Files of one room or customer conversation.</summary>
public sealed record LibraryPlaceSnapshot(
    Guid PlaceId,
    LibraryPlace Place,
    string Name,
    bool IsPrivate,
    bool IsArchived,
    bool IsDeleted,
    long Count,
    long SizeBytes)
{
    /// <summary>The type's name only: what it holds is personal.</summary>
    public override string ToString() => nameof(LibraryPlaceSnapshot);
}

/// <summary>The figures.</summary>
public sealed record LibraryFiguresSnapshot(
    OpStatus Status,
    IReadOnlyList<LibraryTotalSnapshot> Totals,
    IReadOnlyList<LibrarySenderSnapshot> Senders,
    IReadOnlyList<LibraryPlaceSnapshot> Places,
    long AsOfUnixMs);

/// <summary>The answer for one file.</summary>
public sealed record LibraryLinkSnapshot(Guid ObjectId, OpStatus Status, string Url, string FileName, string SenderName)
{
    /// <summary>The type's name only: the URL is a credential and the file name is personal.</summary>
    public override string ToString() => nameof(LibraryLinkSnapshot);
}

/// <summary>The answers of a link request.</summary>
public sealed record LibraryLinksSnapshot(OpStatus Status, IReadOnlyList<LibraryLinkSnapshot> Links);

/// <summary>What happened to one file of a deletion.</summary>
public sealed record LibraryDeletionItemSnapshot(Guid ObjectId, OpStatus Status);

/// <summary>The answer of a deletion.</summary>
public sealed record LibraryDeletionSnapshot(
    OpStatus Status,
    IReadOnlyList<LibraryDeletionItemSnapshot> Items,
    int CopiesDeleted,
    long FreedBytes,
    bool KeptElsewhere);
