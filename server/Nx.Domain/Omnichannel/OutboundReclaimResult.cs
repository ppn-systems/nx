// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Outcome of one stale-claim recovery sweep over an account's outbound jobs.</summary>
/// <param name="Requeued">Jobs returned to pending (never started, or an idempotent recall/reaction).</param>
/// <param name="Failed">Jobs failed permanently (attempts exhausted, or a user-visible send whose outcome is unknown).</param>
public readonly record struct OutboundReclaimResult(int Requeued, int Failed);
