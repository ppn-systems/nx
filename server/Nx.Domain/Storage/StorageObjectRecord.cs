// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Storage;

/// <summary>
/// Organization-scoped metadata record for an object stored in a private S3-compatible bucket.
/// </summary>
public sealed record StorageObjectRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Server-generated object identifier.</summary>
    public required StorageObjectId Id { get; init; }

    /// <summary>Member who requested the upload.</summary>
    public required MemberId UploaderId { get; init; }

    /// <summary>Target room identifier when room-scoped, or <see langword="null"/>.</summary>
    public RoomId? RoomId { get; init; }

    /// <summary>Object purpose category.</summary>
    public StorageObjectPurpose Purpose { get; init; }

    /// <summary>Server-generated private bucket object key.</summary>
    public required string ObjectKey { get; init; }

    /// <summary>Client-supplied display file name (metadata only).</summary>
    public required string OriginalFileName { get; init; }

    /// <summary>Validated MIME content type.</summary>
    public required string ContentType { get; init; }

    /// <summary>Declared byte length.</summary>
    public long SizeBytes { get; init; }

    /// <summary>Optional image pixel width.</summary>
    public int ImageWidth { get; init; }

    /// <summary>Optional image pixel height.</summary>
    public int ImageHeight { get; init; }

    /// <summary>Lifecycle status.</summary>
    public StorageObjectStatus Status { get; init; } = StorageObjectStatus.Pending;

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC commit timestamp, or <see langword="null"/> while pending.</summary>
    public DateTimeOffset? CommittedAt { get; init; }
}
