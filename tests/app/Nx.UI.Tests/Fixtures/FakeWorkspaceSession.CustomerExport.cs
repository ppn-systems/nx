// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Tests.Fixtures;

public sealed partial class FakeWorkspaceSession : ICustomerExportSource
{
    /// <inheritdoc />
    public Task<OpStatus> RequestCustomerExportAsync(Guid contactId, CancellationToken ct = default)
        => Task.FromResult(contactId == Guid.Empty ? OpStatus.NotFound : OpStatus.Ok);
}
