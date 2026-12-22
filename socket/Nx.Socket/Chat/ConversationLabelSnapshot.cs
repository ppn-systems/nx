// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace Nx.Socket.Chat;

/// <summary>
/// Immutable client snapshot of a personal conversation label and its assigned room IDs.
/// </summary>
public sealed record ConversationLabelSnapshot(
    Guid LabelId,
    string Name,
    byte ColorIndex,
    int SortOrder,
    IReadOnlyList<Guid> RoomIds);
