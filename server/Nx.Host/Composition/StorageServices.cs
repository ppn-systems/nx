// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Abstractions.Storage;

namespace Nx.Host.Composition;

/// <summary>Holds the storage collaborators composed for the production host.</summary>
internal sealed record StorageServices
{
    /// <summary>Gets the optional stored-object inspector.</summary>
    public IStoredObjectInspector? Inspector { get; init; }

    /// <summary>Gets the storage service (fail-closed when no signer is available).</summary>
    public required IStorageService Service { get; init; }

    /// <summary>Gets the stored-object writer.</summary>
    public required IStoredObjectWriter Writer { get; init; }
}
