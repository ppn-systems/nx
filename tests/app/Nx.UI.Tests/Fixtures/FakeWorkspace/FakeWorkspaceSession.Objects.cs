// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeObjects? _objectsCalls;

    /// <inheritdoc />
    public IObjectStorageWorkspaceSession Objects => _objectsCalls ??= new FakeObjects(this);

    private sealed class FakeObjects(FakeWorkspaceSession session) : IObjectStorageWorkspaceSession
    {
        /// <inheritdoc />
        public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        {
            _ = ct;
            return Task.FromResult(session._objectBytes.GetValueOrDefault(objectId));
        }

        /// <inheritdoc />
        public bool IsObjectCachedLocally(Guid objectId) => session._locallyCachedImageObjects.Contains(objectId);

        /// <inheritdoc />
        public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
