// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;

namespace Nx.Socket.Storage;

/// <summary>What a page is asked for. A missing bound is empty or zero.</summary>
public sealed record PictureQuery
{
    /// <summary>Order of the list.</summary>
    public PictureSort Sort { get; init; } = PictureSort.Newest;

    /// <summary>Kind of room, or any.</summary>
    public PicturePlace Place { get; init; }

    /// <summary>Only this sender.</summary>
    public Guid SenderId { get; init; }

    /// <summary>Only this room.</summary>
    public Guid RoomId { get; init; }

    /// <summary>Sent at or after.</summary>
    public long FromUnixMs { get; init; }

    /// <summary>Sent before.</summary>
    public long ToUnixMs { get; init; }

    /// <summary>At least this many bytes.</summary>
    public long MinSizeBytes { get; init; }

    /// <summary>The last picture of the page before, or <see langword="null"/> for the first page.</summary>
    public PictureSnapshot? After { get; init; }

    /// <summary>Rows asked for; 0 for the usual page.</summary>
    public int Limit { get; init; }
}

/// <summary>One picture of the library.</summary>
public sealed record PictureSnapshot(
    Guid MessageId,
    Guid ObjectId,
    Guid RoomId,
    PicturePlace Place,
    string PlaceName,
    bool PlaceIsArchived,
    bool PlaceIsDeleted,
    Guid SenderId,
    string SenderName,
    bool SenderIsErased,
    long SentAtUnixMs,
    long SizeBytes,
    int Width,
    int Height,
    string ContentType,
    bool HasText,
    bool IsAlsoElsewhere);

/// <summary>One page.</summary>
public sealed record PicturePageSnapshot(OpStatus Status, IReadOnlyList<PictureSnapshot> Items, bool HasMore);

/// <summary>Pictures of one sender.</summary>
public sealed record PictureSenderSnapshot(Guid MemberId, string Name, bool IsErased, long Count, long SizeBytes);

/// <summary>Pictures of one room.</summary>
public sealed record PicturePlaceSnapshot(
    Guid RoomId,
    PicturePlace Place,
    string Name,
    string OtherName,
    bool IsArchived,
    bool IsDeleted,
    long Count,
    long SizeBytes);

/// <summary>The figures.</summary>
public sealed record PictureFiguresSnapshot(
    OpStatus Status,
    long ChannelCount,
    long ChannelBytes,
    long DirectCount,
    long DirectBytes,
    IReadOnlyList<PictureSenderSnapshot> Senders,
    IReadOnlyList<PicturePlaceSnapshot> Places,
    long AsOfUnixMs);

/// <summary>The answer for one picture.</summary>
public sealed record PictureLinkSnapshot(Guid MessageId, OpStatus Status, string Url, string FileName)
{
    /// <summary>The type's name only: the URL is a credential and the file name is personal.</summary>
    public override string ToString() => nameof(PictureLinkSnapshot);
}

/// <summary>The answers of a link request.</summary>
public sealed record PictureLinksSnapshot(OpStatus Status, IReadOnlyList<PictureLinkSnapshot> Links);
