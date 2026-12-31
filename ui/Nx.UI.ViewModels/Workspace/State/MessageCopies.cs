// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Messages;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>Two copies of one message: whether they say the same, and what the later one takes over from the held one.</summary>
internal static class MessageCopies
{
    /// <summary>Whether both say the same by content. Record equality compares lists by reference; a re-read message has new ones.</summary>
    public static bool IsSame(ChatMessageItem a, ChatMessageItem b)
        => ReferenceEquals(a, b)
            || (a with { Reactions = b.Reactions, MentionedMemberIds = b.MentionedMemberIds } == b
                && a.MentionedMemberIds.SequenceEqual(b.MentionedMemberIds)
                && a.Reactions.Count == b.Reactions.Count
                && a.Reactions.Zip(b.Reactions).All(static pair =>
                    pair.First with { ReactorIds = pair.Second.ReactorIds } == pair.Second
                    && pair.First.ReactorIds.SequenceEqual(pair.Second.ReactorIds)));

    /// <summary>
    /// <paramref name="next"/> with what this device added to <paramref name="held"/> when both have the same stored
    /// object: the picture's bytes and the size read from them. A message that lost its file takes nothing.
    /// </summary>
    public static ChatMessageItem KeepingPicture(this ChatMessageItem next, ChatMessageItem held)
    {
        if (next is not { IsRecalled: false, RemovedFile: RemovedFileKind.None, Attachment: { ImageBytes: null } incoming }
            || incoming.ObjectId == Guid.Empty
            || held.Attachment is not { } added
            || added.ObjectId != incoming.ObjectId)
        {
            return next;
        }

        int width = incoming.ImageWidth > 0 ? incoming.ImageWidth : added.ImageWidth;
        int height = incoming.ImageHeight > 0 ? incoming.ImageHeight : added.ImageHeight;
        return added.ImageBytes is null && width == incoming.ImageWidth && height == incoming.ImageHeight
            ? next
            : next with { Attachment = incoming with { ImageBytes = added.ImageBytes, ImageWidth = width, ImageHeight = height } };
    }
}
