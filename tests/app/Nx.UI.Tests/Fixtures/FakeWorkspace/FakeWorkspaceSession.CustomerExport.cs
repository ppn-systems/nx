// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    /// <inheritdoc />
    public Task<OpStatus> RequestCustomerExportAsync(Guid contactId, CancellationToken ct = default)
        => throw new NotSupportedException();
}
