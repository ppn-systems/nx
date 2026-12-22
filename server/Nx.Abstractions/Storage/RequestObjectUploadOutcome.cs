// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Storage;

/// <summary>
/// Result of requesting an S3 upload ticket.
/// </summary>
public sealed record RequestObjectUploadOutcome
{
    /// <summary>Operation status.</summary>
    public OpStatus Status { get; init; }

    /// <summary>Allocated object identifier.</summary>
    public StorageObjectId ObjectId { get; init; }

    /// <summary>Sidecar base URL.</summary>
    public string SidecarBaseUrl { get; init; } = string.Empty;

    /// <summary>Signed presign ticket.</summary>
    public string PresignTicket { get; init; } = string.Empty;

    /// <summary>Expiration timestamp in UTC Unix milliseconds.</summary>
    public long ExpiresAtUnixMs { get; init; }
}
