// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Domain.Storage;

/// <summary>
/// Signed short-lived ticket authorizing <c>Nx.Sidecar</c> to issue a presigned S3 upload or download URL.
/// </summary>
public sealed record StoragePresignTicket
{
    /// <summary><c>PUT</c> or <c>GET</c> for clients; <c>HEAD</c> or <c>DELETE</c> are signed only by the Host for its own verification and sweep calls and are never returned to a client.</summary>
    public required string Method { get; init; }

    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Object identifier.</summary>
    public required StorageObjectId ObjectId { get; init; }

    /// <summary>Server-generated private bucket object key.</summary>
    public required string ObjectKey { get; init; }

    /// <summary>Validated MIME content type.</summary>
    public required string ContentType { get; init; }

    /// <summary>Declared object size in bytes.</summary>
    public long SizeBytes { get; init; }

    /// <summary>Ticket expiry timestamp in UTC Unix milliseconds.</summary>
    public long ExpiresAtUnixMs { get; init; }
}
