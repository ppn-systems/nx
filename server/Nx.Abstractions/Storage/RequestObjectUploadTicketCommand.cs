// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Storage;

/// <summary>
/// Command requesting an S3 upload ticket.
/// </summary>
public sealed record RequestObjectUploadTicketCommand
{
    /// <summary>Object purpose.</summary>
    public StorageObjectPurpose Purpose { get; init; }

    /// <summary>Target room identifier when room-scoped.</summary>
    public RoomId? RoomId { get; init; }

    /// <summary>Original file name (stored as metadata only).</summary>
    public required string OriginalFileName { get; init; }

    /// <summary>Declared MIME content type.</summary>
    public required string ContentType { get; init; }

    /// <summary>Declared byte size.</summary>
    public long SizeBytes { get; init; }

    /// <summary>Optional image width.</summary>
    public int ImageWidth { get; init; }

    /// <summary>Optional image height.</summary>
    public int ImageHeight { get; init; }
}
