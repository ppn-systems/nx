// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Board;

/// <summary>A reminder whose time came and that has not fired: also the position a page of them is read after.</summary>
public readonly record struct DueReminder(BoardItemId ItemId, RoomId RoomId, DateTimeOffset DueAt);
