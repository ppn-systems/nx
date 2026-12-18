// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Realtime;

/// <summary>
/// Transport-agnostic realtime fan-out and session disconnect seam implemented by <c>Nx.Handlers</c>.
/// Consumers should prefer the narrower segregated interfaces when possible.
/// </summary>
public interface IRealtimePublisher
    : IRealtimeGroupManager,
      IChatRealtimeNotifier,
      ISessionRealtimeControl
{
}
