// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Polls;
using Nx.Socket.Chat.Polls;

namespace Nx.Socket.Chat.Messages;

/// <summary>Copies chat message wire types into snapshots.</summary>
internal static class ChatMessageMapper
{
    internal static ChatMessageSnapshot[] CopyMessages(MessageWire[]? messages)
        => messages is null ? [] : [.. messages.Select(CopyMessage)];

    internal static ChatMessageSnapshot CopyMessage(MessageWire wire)
    {
        Guid[] mentions = wire.MentionIds is null || wire.MentionIds.Length == 0
            ? []
            : (Guid[])wire.MentionIds.Clone();

        return new ChatMessageSnapshot(
            wire.MessageId,
            wire.RoomId,
            wire.RoomSeq,
            wire.ModSeq,
            wire.SenderMemberId,
            wire.ClientMessageId,
            wire.Kind,
            wire.ReplyToMessageId,
            wire.Body ?? string.Empty,
            mentions,
            wire.MentionAll,
            wire.CreatedAtUnixMs,
            wire.EditedAtUnixMs,
            wire.IsRecalled,
            wire.IsPinned,
            wire.AttachmentObjectId,
            wire.AttachmentFileName ?? string.Empty,
            wire.AttachmentContentType ?? string.Empty,
            wire.AttachmentSizeBytes,
            wire.AttachmentWidth,
            wire.AttachmentHeight,
            wire.ExpiresAtUnixMs,
            wire.SenderErased,
            CopyReactions(wire.Reactions),
            wire.Polls is [var poll, ..] ? CopyPoll(poll) : null,
            wire.RemovedFile);
    }

    internal static ChatPollSnapshot CopyPoll(PollWire wire)
        => new(
            wire.Options is null ? [] : (string[])wire.Options.Clone(),
            wire.Counts is null ? [] : (int[])wire.Counts.Clone(),
            wire.VoterCount,
            wire.Multiple,
            wire.Anonymous,
            wire.ClosesAtUnixMs,
            wire.ClosedAtUnixMs,
            wire.Version,
            wire.HasViewerMask ? wire.ViewerMask : null);

    internal static ChatReactionSnapshot[] CopyReactions(ReactionWire[]? reactions)
        => reactions is null
            ? []
            : [.. reactions.Select(static chip => new ChatReactionSnapshot(
                chip.Emoji ?? string.Empty,
                chip.Count,
                chip.ReactedByMe,
                chip.ReactorIds is null ? [] : [.. chip.ReactorIds]))];
}
