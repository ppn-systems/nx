// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Socket.Omnichannel.Conversations;

/// <summary>
/// Immutable client-side snapshot of an omnichannel conversation copied out of pooled wire packets.
/// </summary>
/// <param name="ConversationId">Wire field of the same name.</param>
/// <param name="ChannelAccountId">Wire field of the same name.</param>
/// <param name="Channel">Wire field of the same name.</param>
/// <param name="ContactId">Wire field of the same name.</param>
/// <param name="ContactDisplayName">Wire field of the same name.</param>
/// <param name="ContactAvatarObjectId">Wire field of the same name.</param>
/// <param name="LastSeq">Wire field of the same name.</param>
/// <param name="LastReadSeq">Wire field of the same name.</param>
/// <param name="UnreadCount">Wire field of the same name.</param>
/// <param name="LastMessageAtUnixMs">Wire field of the same name.</param>
/// <param name="LastMessagePreview">Wire field of the same name.</param>
/// <param name="AssigneeMemberIds">Wire field of the same name.</param>
/// <param name="TagIds">Wire field of the same name.</param>
/// <param name="Kind">Whether the conversation is a direct thread or a multi-party group.</param>
/// <param name="GroupMemberCount">Participant count for a group; 0 when unknown or for direct conversations.</param>
/// <param name="Pinned">Whether the conversation is pinned (shared by every member of the channel account).</param>
/// <param name="MutedUntilUnixMs">Mute end in Unix milliseconds; 0 never muted, -1 muted forever.</param>
/// <param name="ManualUnread">Whether the conversation is manually marked unread.</param>
/// <param name="ReplyDeadlineAtUnixMs">When the platform stops accepting replies, in Unix milliseconds; 0 = no reply window.</param>
/// <param name="LastModSeq">Wire field of the same name.</param>
/// <param name="OpenDealStageId">Step of the contact's open deal; <see cref="Guid.Empty"/> = no open deal.</param>
/// <param name="FollowUpDueAtUnixMs">Due time of the contact's open follow-up in Unix milliseconds; 0 = none.</param>
/// <param name="IsStranger">Whether the person asked to be a friend and is not one.</param>
public sealed record ConversationSnapshot(
    Guid ConversationId,
    Guid ChannelAccountId,
    ChannelKind Channel,
    Guid ContactId,
    string ContactDisplayName,
    Guid ContactAvatarObjectId,
    long LastSeq,
    long LastReadSeq,
    int UnreadCount,
    long LastMessageAtUnixMs,
    string LastMessagePreview,
    IReadOnlyList<Guid> AssigneeMemberIds,
    IReadOnlyList<Guid> TagIds,
    ChannelConversationKind Kind = ChannelConversationKind.Direct,
    int GroupMemberCount = 0,
    bool Pinned = false,
    long MutedUntilUnixMs = 0,
    bool ManualUnread = false,
    long ReplyDeadlineAtUnixMs = 0,
    long LastModSeq = 0,
    Guid OpenDealStageId = default,
    long FollowUpDueAtUnixMs = 0,
    bool IsStranger = false);
