// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Messages;
using Nx.Socket.Chat.Polls;

namespace Nx.Socket.Chat.Messages;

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
    MessageKind Kind,
    Guid ReplyToMessageId,
    string Body,
    IReadOnlyList<Guid> MentionIds,
    bool MentionAll,
    long CreatedAtUnixMs,
    long EditedAtUnixMs,
    bool IsRecalled,
    bool IsPinned = false,
    Guid AttachmentObjectId = default,
    string AttachmentFileName = "",
    string AttachmentContentType = "",
    long AttachmentSizeBytes = 0,
    int AttachmentWidth = 0,
    int AttachmentHeight = 0,
    long ExpiresAtUnixMs = 0,
    bool SenderErased = false,
    IReadOnlyList<ChatReactionSnapshot>? Reactions = null,
    ChatPollSnapshot? Poll = null,
    RemovedFileKind RemovedFile = RemovedFileKind.None);
