// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Accounts;

/// <summary>The commands claimed for a connector pass and how many stale commands were expired in the same transaction.</summary>
/// <param name="Commands">Claimed commands.</param>
/// <param name="Expired">Number of stale commands expired by the same call.</param>
public sealed record ConnectorCommandClaim(IReadOnlyList<ConnectorCommandRecord> Commands, int Expired);
