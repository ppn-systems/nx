// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Storage;

/// <summary>
/// Lifecycle status of a tracked S3 object metadata record.
/// </summary>
public enum StorageObjectStatus : short
{
    /// <summary>Upload ticket issued; awaiting client PUT completion.</summary>
    Pending = 1,

    /// <summary>Upload confirmed by the client and available for authorized download.</summary>
    Committed = 2,

    /// <summary>Queued by the retention purge for physical deletion; never downloadable, removed once the stored object is confirmed gone.</summary>
    PendingDelete = 3,

    /// <summary>The attachment's message was recalled: the object is never downloadable again and awaits purge by a later sweep.</summary>
    Recalled = 4,
}
