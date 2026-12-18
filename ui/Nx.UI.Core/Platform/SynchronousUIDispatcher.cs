// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;

namespace Nx.UI.Core.Platform;

/// <summary>
/// Synchronous <see cref="IUIDispatcher"/> used by unit tests.
/// </summary>
public sealed class SynchronousUIDispatcher : IUIDispatcher
{
    /// <inheritdoc />
    public bool CheckAccess() => true;

    /// <inheritdoc />
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
    }

    /// <inheritdoc />
    public Task InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
        return Task.CompletedTask;
    }
}
