// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Push;

/// <summary>Row counts of one recovery pass: rows returned from sending to pending or failed, and rows failed as expired.</summary>
public readonly record struct PushRecoveryResult(int Released, int Expired);
