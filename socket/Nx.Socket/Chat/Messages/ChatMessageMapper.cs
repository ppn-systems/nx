// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Polls;
using Nx.Socket.Chat.Polls;

namespace Nx.Socket.Chat.Messages;

/// <summary>Copies chat message wire types into snapshots.</summary>
internal static class ChatMessageMapper
{
    internal static IReadOnlyList<ChatMessageSnapshot> CopyMessages(MessageWire[]? messages)
    {
        if (messages is null || messages.Length == 0)
        {
            return [];
        }

        ChatMessageSnapshot[] snapshots = new ChatMessageSnapshot[messages.Length];
        for (int i = 0; i < messages.Length; i++)
        {
            snapshots[i] = CopyMessage(messages[i]);
        }

        return snapshots;
    }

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

    internal static IReadOnlyList<ChatReactionSnapshot> CopyReactions(ReactionWire[]? reactions)
    {
        if (reactions is null || reactions.Length == 0)
        {
            return [];
        }

        ChatReactionSnapshot[] chips = new ChatReactionSnapshot[reactions.Length];
        for (int i = 0; i < chips.Length; i++)
        {
            ReactionWire chip = reactions[i];
            Guid[] reactorIds = chip.ReactorIds is null || chip.ReactorIds.Length == 0 ? [] : (Guid[])chip.ReactorIds.Clone();
            chips[i] = new ChatReactionSnapshot(chip.Emoji ?? string.Empty, chip.Count, chip.ReactedByMe, reactorIds);
        }

        return chips;
    }
}
