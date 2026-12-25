// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Storage;

namespace Nx.Sidecar.Storage;

/// <summary>Creates short-lived presigned object-storage URLs.</summary>
public interface IObjectUrlPresigner
{
    /// <summary>
    /// Creates a presigned URL for the ticket method (<c>PUT</c> or <c>GET</c> for clients, <c>HEAD</c> or <c>DELETE</c> for the Host),
    /// binding the ticket's content type (and size for uploads) into the signature. An upload URL also signs
    /// <c>If-None-Match: *</c>, so it writes its key once.
    /// </summary>
    string CreatePresignedUrl(StoragePresignTicket ticket, DateTimeOffset nowUtc, TimeSpan lifetime);
}
