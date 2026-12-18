// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Showcase.Fakes;

/// <summary>
/// Synchronous <see cref="IUIDispatcher"/> used by unit tests.
/// </summary>
public sealed class SynchronousUIDispatcher : IUIDispatcher
{
    /// <inheritdoc />
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
    }
}
