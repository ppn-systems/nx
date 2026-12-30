// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;

namespace Nx.Abstractions.Storage;

/// <summary>
/// Result of requesting a finished download link.
/// </summary>
public sealed record RequestObjectDownloadLinkOutcome
{
    /// <summary>Operation status.</summary>
    public OpStatus Status { get; init; }

    /// <summary>The finished link, set only on <see cref="OpStatus.Ok"/>.</summary>
    public StorageLink? Link { get; init; }
}
