// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.Core.Messages;

/// <summary>
/// Aggregated emoji reaction pill attached to a message.
/// </summary>
public sealed record ReactionSummaryItem(string Emoji, int Count, bool ReactedByMe)
{
    /// <summary>First reactors of the chip as reported by the server (internal chat only); lets a client derive "mine" from a viewer-neutral push.</summary>
    public IReadOnlyList<Guid> ReactorIds { get; init; } = [];
}
