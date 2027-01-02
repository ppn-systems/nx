// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;

namespace Nx.Host.Composition;

/// <summary>Holds the storage collaborators composed for the production host.</summary>
internal sealed record StorageServices
{
    /// <summary>Gets the optional stored-object client.</summary>
    public IStoredObjectClient? ObjectClient { get; init; }

    /// <summary>Gets the storage service (fail-closed when no signer is available).</summary>
    public required IStorageService Service { get; init; }

    /// <summary>Gets the transfer of staff record files (fail-closed with the storage service).</summary>
    public required IStaffFileTransfer StaffFiles { get; init; }

    /// <summary>Gets the storage use and limit service.</summary>
    public required IStorageUsageService Usage { get; init; }

    /// <summary>Gets the file library.</summary>
    public required IFileLibraryService Library { get; init; }

    /// <summary>Drops the held figures and quota of an organization, after files of it were deleted.</summary>
    public required Action<OrganizationId> ForgetFigures { get; init; }

    /// <summary>Gets the stored-object writer.</summary>
    public required IStoredObjectWriter Writer { get; init; }
}
