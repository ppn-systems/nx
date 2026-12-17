// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat;

namespace Nx.Socket.Chat;

/// <summary>
/// Immutable client-side snapshot of a chat message copied out of pooled wire packets.
/// </summary>
public sealed record ChatMessageSnapshot(
    Guid MessageId,
    Guid RoomId,
    long RoomSeq,
    long ModSeq,
    Guid SenderId,
    Guid ClientMessageId,
    MessageKindWire Kind,
    Guid ReplyToMessageId,
    string Body,
    IReadOnlyList<Guid> MentionIds,
    bool MentionAll,
    long CreatedAtUnixMs,
    long EditedAtUnixMs,
    bool IsRecalled);
