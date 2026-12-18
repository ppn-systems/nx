// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
}
