// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;

namespace Nx.Socket.Omnichannel;

/// <summary>
/// Immutable client-side snapshot of an omnichannel conversation copied out of pooled wire packets.
/// </summary>
public sealed record OmniConversationSnapshot(
    Guid ConversationId,
    Guid ChannelAccountId,
    ChannelKind Channel,
    Guid ContactId,
    string ContactDisplayName,
    Guid ContactAvatarObjectId,
    OmniConversationState State,
    long LastSeq,
    long LastReadSeq,
    int UnreadCount,
    long LastMessageAtUnixMs,
    string LastMessagePreview,
    IReadOnlyList<Guid> AssigneeMemberIds,
    long LastInboundAtUnixMs,
    IReadOnlyList<Guid> TagIds,
    bool HasPhone,
    long WaitingSinceUnixMs,
    long LastOutboundAtUnixMs);
