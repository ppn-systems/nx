// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Platform.Abstractions;

/// <summary>
/// UI-thread marshaling abstraction so ViewModels remain independent of the UI framework dispatcher.
/// </summary>
public interface IUIDispatcher
{
    /// <summary>Posts work onto the UI thread without awaiting completion.</summary>
    void Post(Action action);
}
