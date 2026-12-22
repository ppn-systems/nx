// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Storage;

/// <summary>
/// Result of requesting an S3 download ticket.
/// </summary>
public sealed record RequestObjectDownloadOutcome
{
    /// <summary>Operation status.</summary>
    public OpStatus Status { get; init; }

    /// <summary>Object identifier.</summary>
    public StorageObjectId ObjectId { get; init; }

    /// <summary>Sidecar base URL.</summary>
    public string SidecarBaseUrl { get; init; } = string.Empty;

    /// <summary>Signed presign ticket.</summary>
    public string PresignTicket { get; init; } = string.Empty;

    /// <summary>Original file name.</summary>
    public string OriginalFileName { get; init; } = string.Empty;

    /// <summary>MIME content type.</summary>
    public string ContentType { get; init; } = string.Empty;

    /// <summary>Byte size.</summary>
    public long SizeBytes { get; init; }

    /// <summary>Expiration timestamp in UTC Unix milliseconds.</summary>
    public long ExpiresAtUnixMs { get; init; }
}
