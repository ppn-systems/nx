// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Socket.Chat.Messages;

/// <summary>
/// Immutable client-side aggregated reaction chip copied out of a pooled wire packet.
/// </summary>
/// <param name="Emoji">Canonical emoji of the chip.</param>
/// <param name="Count">Number of members that picked the emoji.</param>
/// <param name="ReactedByMe">Whether the server flagged the chip as the receiving member's own; false in broadcast pushes.</param>
/// <param name="ReactorIds">First reactors of the chip, capped by the server.</param>
public sealed record ChatReactionSnapshot(string Emoji, int Count, bool ReactedByMe, IReadOnlyList<Guid> ReactorIds);
