// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Avalonia.Threading;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Shell.Platform;

/// <summary>
/// <see cref="IUIDispatcher"/> implementation backed by Avalonia's <see cref="Dispatcher.UIThread"/>. Make it on the UI
/// thread: the dispatcher is taken once, so that a post from a pool thread never reads the static property.
/// </summary>
public sealed class UIDispatcher : IUIDispatcher
{
    private readonly Dispatcher _ui = Dispatcher.UIThread;

    /// <inheritdoc />
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _ui.Post(action);
    }
}
