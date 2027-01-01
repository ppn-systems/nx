// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Chat.Messages;

/// <summary>Immutable client-side snapshot of a read-receipt push for a small room.</summary>
public sealed record RoomReadReceiptPush(Guid RoomId, Guid MemberId, long LastReadSeq);
