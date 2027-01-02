// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Workspace.Abstractions;

/// <summary>
/// The part of an <see cref="IWorkspaceSession"/> that reports a call finally rejected as rate limited.
/// </summary>
public interface IRateLimitWorkspaceSession
{
    /// <summary>Raised on a background thread when a call was finally rejected as rate limited.</summary>
    event Action? RateLimited;
}
