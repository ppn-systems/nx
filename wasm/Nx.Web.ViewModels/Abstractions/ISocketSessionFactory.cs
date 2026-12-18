// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Abstractions;

/// <summary>
/// Creates a fresh, not yet connected socket session per connection attempt.
/// </summary>
public interface ISocketSessionFactory
{
    /// <summary>Creates a new session.</summary>
    ISocketSession Create();
}
