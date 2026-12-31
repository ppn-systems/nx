// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles.Storage;

/// <summary>Configurable <see cref="IStoredObjectInspector"/> that records every call.</summary>
public sealed class FakeStoredObjectInspector : IStoredObjectInspector
{
    private readonly Lock _gate = new();
    private readonly List<string> _headKeys = [];
    private readonly List<string> _deletedKeys = [];

    /// <summary>Probe returned by <see cref="HeadAsync"/>.</summary>
    public StoredObjectProbe Probe { get; set; } = new(StoredObjectProbeStatus.Missing, 0, string.Empty);

    /// <summary>Result returned by <see cref="DeleteAsync"/>.</summary>
    public bool DeleteResult { get; set; } = true;

    /// <summary>Object keys that always fail to delete (return <see langword="false"/>).</summary>
    public HashSet<string> FailingDeleteKeys { get; } = [];

    /// <summary>Object keys probed so far.</summary>
    public IReadOnlyList<string> HeadKeys
    {
        get
        {
            lock (_gate)
            {
                return [.. _headKeys];
            }
        }
    }

    /// <summary>Object keys deleted (or attempted) so far.</summary>
    public IReadOnlyList<string> DeletedKeys
    {
        get
        {
            lock (_gate)
            {
                return [.. _deletedKeys];
            }
        }
    }

    /// <inheritdoc />
    public Task<StoredObjectProbe> HeadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
    {
        lock (_gate)
        {
            _headKeys.Add(objectKey);
        }

        return Task.FromResult(this.Probe);
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
    {
        lock (_gate)
        {
            _deletedKeys.Add(objectKey);
        }

        return Task.FromResult(this.DeleteResult && !this.FailingDeleteKeys.Contains(objectKey));
    }
}
