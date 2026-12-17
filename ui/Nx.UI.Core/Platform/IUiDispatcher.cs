// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;

namespace Nx.UI.Core.Platform;

/// <summary>
/// UI-thread marshaling abstraction so ViewModels remain independent of Avalonia's <c>Dispatcher</c>.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>Returns <see langword="true"/> when the caller is already on the UI thread.</summary>
    bool CheckAccess();

    /// <summary>Posts work onto the UI thread without awaiting completion.</summary>
    void Post(Action action);

    /// <summary>Executes <paramref name="action"/> on the UI thread asynchronously.</summary>
    Task InvokeAsync(Action action);
}
