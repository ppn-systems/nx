// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;

namespace Nx.UI.ViewModels.Workspace.Timeline.MessageActions;

/// <summary>Decides whether a message offers the reaction picker and builds its six picker choices.</summary>
internal static class ReactionBarBuilder
{
    /// <summary>Gets the palette a room's picker uses: internal chat uses <see cref="ChannelPresentationTable.InternalReactions"/>, a channel room the palette of its platform (or <see langword="null"/>).</summary>
    internal static ReactionPalette? PaletteOf(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return room.ExternalChannel is null
            ? ChannelPresentationTable.InternalReactions
            : ChannelPresentationTable.For(room.ExternalChannel).Reactions;
    }

    /// <summary>
    /// True for a sent message of a channel room whose platform has a reaction palette, or for a sequenced user message of an
    /// internal room (internal messages are mapped as <see cref="MessageDeliveryState.Seen"/>, so the <see cref="MessageDeliveryState.Sent"/> test does not apply).
    /// </summary>
    internal static bool OffersPicker(ConversationRoomItem room, ChatMessageItem msg)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(msg);

        if (msg.IsInternalNote || msg.IsRecalled || MessageActionPolicy.IsReadOnly(room) || !GroupConversationPolicy.AllowsReaction(room))
        {
            return false;
        }

        return (room.ExternalChannel is not null && ChannelPresentationTable.For(room.ExternalChannel).Reactions is not null && msg.DeliveryState == MessageDeliveryState.Sent)
            || (room.Section == WorkspaceSection.InternalChat && msg.RoomSeq > 0 && !msg.IsSystem);
    }

    /// <summary>Resolves the localized name of every choice of <paramref name="palette"/> through <paramref name="resolveName"/>, in palette order.</summary>
    internal static string[] ResolveChoiceNames(ReactionPalette palette, Func<string, string> resolveName)
    {
        ArgumentNullException.ThrowIfNull(palette);
        string[] names = new string[palette.Choices.Count];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = resolveName(palette.Choices[i].NameKey);
        }

        return names;
    }

    /// <summary>
    /// Builds one choice per palette emoji; the one the viewer already picked is marked selected.
    /// <paramref name="choiceNames"/> is aligned with <paramref name="palette"/>.
    /// </summary>
    internal static List<ReactionChoiceViewModel> BuildChoices(
        ChatMessageItem msg,
        ReactionPalette palette,
        IReadOnlyList<string> choiceNames,
        string selectedText,
        Func<string, Task> toggleAsync)
    {
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(choiceNames);
        if (choiceNames.Count != palette.Choices.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(choiceNames), choiceNames.Count, "Expected one name per palette choice.");
        }

        string mine = string.Empty;
        for (int i = 0; i < msg.Reactions.Count; i++)
        {
            if (msg.Reactions[i].ReactedByMe)
            {
                mine = msg.Reactions[i].Emoji;
            }
        }

        List<ReactionChoiceViewModel> choices = new(palette.Choices.Count);
        for (int c = 0; c < palette.Choices.Count; c++)
        {
            string emoji = palette.Choices[c].Emoji;
            bool isMine = string.Equals(mine, emoji, StringComparison.Ordinal);
            choices.Add(new ReactionChoiceViewModel(
                emoji,
                isMine ? $"{choiceNames[c]}, {selectedText}" : choiceNames[c],
                isMine,
                new AsyncRelayCommand(() => toggleAsync(emoji))));
        }

        return choices;
    }
}
