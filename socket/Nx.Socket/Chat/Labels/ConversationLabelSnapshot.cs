// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Socket.Chat.Labels;

/// <summary>
/// Immutable client snapshot of a personal conversation label and its assigned room IDs.
/// </summary>
public sealed record ConversationLabelSnapshot(
    Guid LabelId,
    string Name,
    byte ColorIndex,
    int SortOrder,
    IReadOnlyList<Guid> RoomIds);
