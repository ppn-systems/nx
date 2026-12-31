// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Storage;

namespace Nx.Host.Composition;

/// <summary>Holds the storage collaborators composed for the production host.</summary>
internal sealed record StorageServices
{
    /// <summary>Gets the optional stored-object inspector.</summary>
    public IStoredObjectInspector? Inspector { get; init; }

    /// <summary>Gets the storage service (fail-closed when no signer is available).</summary>
    public required IStorageService Service { get; init; }

    /// <summary>Gets the storage use and limit service.</summary>
    public required IStorageUsageService Usage { get; init; }

    /// <summary>Gets the picture library.</summary>
    public required IPictureLibraryService Pictures { get; init; }

    /// <summary>Gets the stored-object writer.</summary>
    public required IStoredObjectWriter Writer { get; init; }
}
