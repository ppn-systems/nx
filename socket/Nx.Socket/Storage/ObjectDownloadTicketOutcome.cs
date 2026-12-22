// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;

namespace Nx.Socket.Storage;

/// <summary>
/// Result of requesting a download ticket for private S3 storage.
/// </summary>
public sealed record ObjectDownloadTicketOutcome(
    OpStatus Status,
    Guid ObjectId,
    string SidecarBaseUrl,
    string PresignTicket,
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    long ExpiresAtUnixMs)
{
    /// <summary>True when <see cref="Status"/> is <see cref="OpStatus.Ok"/>.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
