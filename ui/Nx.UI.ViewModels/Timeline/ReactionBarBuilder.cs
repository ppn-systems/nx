// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Timeline;

/// <summary>Decides whether a message offers the reaction picker and builds its six picker choices.</summary>
internal static class ReactionBarBuilder
{
    /// <summary>
    /// True for a sent Zalo message, or for a sequenced user message of an internal room (internal messages are mapped as
    /// <see cref="MessageDeliveryState.Seen"/>, so the Zalo <see cref="MessageDeliveryState.Sent"/> test does not apply).
    /// </summary>
    internal static bool OffersPicker(ConversationRoomItem room, ChatMessageItem msg)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(msg);

        if (msg.IsInternalNote || msg.IsRecalled || room.IsOverseeReadOnly)
        {
            return false;
        }

        return (room.ExternalChannel == ExternalChannelKind.ZaloPersonal && msg.DeliveryState == MessageDeliveryState.Sent)
            || (room.Section == WorkspaceSection.InternalChat && msg.RoomSeq > 0 && !msg.IsSystem);
    }

    /// <summary>Resolves the localized name of every catalog choice through <paramref name="resolveName"/>, in <see cref="ZaloReactionCatalog.Choices"/> order.</summary>
    internal static string[] ResolveChoiceNames(Func<string, string> resolveName)
    {
        string[] names = new string[ZaloReactionCatalog.Choices.Count];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = resolveName(ZaloReactionCatalog.Choices[i].NameKey);
        }

        return names;
    }

    /// <summary>
    /// Builds one choice per catalog emoji; the one the viewer already picked is marked selected.
    /// <paramref name="choiceNames"/> is aligned with <see cref="ZaloReactionCatalog.Choices"/>.
    /// </summary>
    internal static List<ReactionChoiceViewModel> BuildChoices(
        Guid roomId,
        ChatMessageItem msg,
        IReadOnlyList<string> choiceNames,
        Func<Guid, Guid, string, Task> toggleReactionAsync)
    {
        ArgumentNullException.ThrowIfNull(choiceNames);
        if (choiceNames.Count != ZaloReactionCatalog.Choices.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(choiceNames), choiceNames.Count, "Expected one name per catalog choice.");
        }

        string mine = string.Empty;
        for (int i = 0; i < msg.Reactions.Count; i++)
        {
            if (msg.Reactions[i].ReactedByMe)
            {
                mine = msg.Reactions[i].Emoji;
            }
        }

        Guid messageId = msg.MessageId;
        List<ReactionChoiceViewModel> choices = new(ZaloReactionCatalog.Choices.Count);
        for (int c = 0; c < ZaloReactionCatalog.Choices.Count; c++)
        {
            string emoji = ZaloReactionCatalog.Choices[c].Emoji;
            choices.Add(new ReactionChoiceViewModel(
                emoji,
                choiceNames[c],
                string.Equals(mine, emoji, StringComparison.Ordinal),
                new AsyncRelayCommand(() => toggleReactionAsync(roomId, messageId, emoji))));
        }

        return choices;
    }
}
