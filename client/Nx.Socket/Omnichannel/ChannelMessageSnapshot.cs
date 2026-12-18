// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Omnichannel;

namespace Nx.Socket.Omnichannel;

/// <summary>
/// Immutable client-side snapshot of an omnichannel message or internal note.
/// </summary>
public sealed record ChannelMessageSnapshot(
    Guid MessageId,
    Guid ConversationId,
    long Seq,
    MessageDirection Direction,
    Guid SenderMemberId,
    Guid ClientMessageId,
    string Body,
    Guid AttachmentObjectId,
    string AttachmentFileName,
    string AttachmentContentType,
    long AttachmentSizeBytes,
    DeliveryState DeliveryState,
    long CreatedAtUnixMs,
    Guid QuotedMessageId,
    bool IsRecalled,
    Reaction CustomerReaction,
    Reaction AgentReaction);
