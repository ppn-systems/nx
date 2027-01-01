// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Socket.Connection.Abstractions;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// Creates a fresh, not yet connected socket session per connection attempt.
/// </summary>
public interface ISocketSessionFactory
{
    /// <summary>Creates a new session.</summary>
    ISocketSession Create();
}
