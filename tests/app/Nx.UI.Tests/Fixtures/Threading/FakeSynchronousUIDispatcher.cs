// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.Tests.Fixtures.Threading;

/// <summary>
/// Synchronous <see cref="IUIDispatcher"/> used by unit tests.
/// </summary>
public sealed class FakeSynchronousUIDispatcher : IUIDispatcher
{
    /// <inheritdoc />
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
    }
}
