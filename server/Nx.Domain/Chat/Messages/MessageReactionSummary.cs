// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Messages;

/// <summary>
/// Aggregated reaction chip of one emoji on a message.
/// </summary>
/// <param name="Emoji">Canonical emoji.</param>
/// <param name="Count">Number of members that picked the emoji.</param>
/// <param name="ReactedByMe">Whether the viewer picked the emoji; false for viewer-neutral aggregates.</param>
/// <param name="ReactorIds">First reactors ordered by reaction time, capped for transport.</param>
public sealed record MessageReactionSummary(string Emoji, int Count, bool ReactedByMe, IReadOnlyList<MemberId> ReactorIds);
