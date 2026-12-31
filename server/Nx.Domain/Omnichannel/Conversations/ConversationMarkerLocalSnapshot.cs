// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>The local marker states of one channel account together with the database time of the read.</summary>
/// <param name="ReadAt">The database clock (<c>now()</c> of the reading transaction), never the connector clock.</param>
/// <param name="States">One entry per conversation of the account.</param>
public sealed record ConversationMarkerLocalSnapshot(DateTimeOffset ReadAt, IReadOnlyList<ConversationMarkerLocalState> States);
