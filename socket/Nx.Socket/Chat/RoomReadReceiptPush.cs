// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Socket.Chat;

/// <summary>Immutable client-side snapshot of a read-receipt push for a small room.</summary>
public sealed record RoomReadReceiptPush(Guid RoomId, Guid MemberId, long LastReadSeq);
