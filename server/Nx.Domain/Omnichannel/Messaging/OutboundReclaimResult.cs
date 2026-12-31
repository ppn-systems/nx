// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>Outcome of one stale-claim recovery sweep over an account's outbound jobs.</summary>
/// <param name="Requeued">Jobs returned to pending (never started, or an idempotent reaction).</param>
/// <param name="Failed">Jobs failed permanently (attempts exhausted, or a user-visible send whose outcome is unknown).</param>
public readonly record struct OutboundReclaimResult(int Requeued, int Failed);
