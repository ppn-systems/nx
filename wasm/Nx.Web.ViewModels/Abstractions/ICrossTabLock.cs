// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// Cross-tab mutual exclusion (<c>navigator.locks</c>). Implementations without the Web Locks API run the body unlocked.
/// </summary>
public interface ICrossTabLock
{
    /// <summary>Runs <paramref name="body"/> while holding the exclusive lock named <paramref name="name"/>.</summary>
    Task<T> RunExclusiveAsync<T>(string name, Func<Task<T>> body, CancellationToken ct = default);
}
