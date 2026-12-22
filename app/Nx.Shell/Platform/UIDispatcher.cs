// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Threading;
using Nx.UI.Core.Abstractions;

namespace Nx.Shell.Platform;

/// <summary>
/// <see cref="IUIDispatcher"/> implementation backed by Avalonia's <see cref="Dispatcher.UIThread"/>.
/// </summary>
public sealed class UIDispatcher : IUIDispatcher
{
    /// <inheritdoc />
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Dispatcher.UIThread.Post(action);
    }
}
