// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Storage;

/// <summary>
/// Result of requesting a finished upload link.
/// </summary>
public sealed record RequestObjectUploadLinkOutcome
{
    /// <summary>Operation status.</summary>
    public OpStatus Status { get; init; }

    /// <summary>Allocated object identifier.</summary>
    public StorageObjectId ObjectId { get; init; }

    /// <summary>The finished link, set only on <see cref="OpStatus.Ok"/>.</summary>
    public StorageLink? Link { get; init; }

    /// <summary>The content type the PUT must declare.</summary>
    public string ContentType { get; init; } = string.Empty;
}
