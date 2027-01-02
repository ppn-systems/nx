// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>Resolves personal-label filters (button text, matching friend ids, primary label of a room) for Contacts.</summary>
internal sealed class ContactLabelLookup(
    LocalizationService localization,
    Func<IReadOnlyList<ConversationRoomItem>> roomsProvider,
    Func<IReadOnlyList<ConversationLabelItem>> labelsProvider)
{
    /// <summary>Current personal labels.</summary>
    public IReadOnlyList<ConversationLabelItem> Labels => labelsProvider();

    /// <summary>Returns the peers of direct rooms carrying <paramref name="labelId"/>, or <see langword="null"/> for no filter.</summary>
    public HashSet<Guid>? ResolveFriendIdsForLabel(Guid? labelId)
    {
        if (labelId is null)
        {
            return null;
        }

        IReadOnlyList<ConversationLabelItem> labels = labelsProvider();
        HashSet<Guid> targetRooms = [];
        for (int i = 0; i < labels.Count; i++)
        {
            if (labels[i].LabelId == labelId.Value)
            {
                for (int r = 0; r < labels[i].RoomIds.Count; r++)
                {
                    _ = targetRooms.Add(labels[i].RoomIds[r]);
                }

                break;
            }
        }

        HashSet<Guid> peerIds = [];
        IReadOnlyList<ConversationRoomItem> rooms = roomsProvider();
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem room = rooms[i];
            if (room.Kind == ConversationKind.Direct
                && room.PeerMemberId != Guid.Empty
                && targetRooms.Contains(room.RoomId))
            {
                _ = peerIds.Add(room.PeerMemberId);
            }
        }

        return peerIds;
    }

    /// <summary>Returns the localized filter-button label for <paramref name="labelId"/>.</summary>
    public string ResolveFilterLabel(Guid? labelId)
    {
        if (labelId is null)
        {
            return localization.ContactsFilterAll;
        }

        IReadOnlyList<ConversationLabelItem> labels = labelsProvider();
        for (int i = 0; i < labels.Count; i++)
        {
            if (labels[i].LabelId == labelId.Value)
            {
                return localization.Format(nameof(LocalizationService.ContactsFilterByLabelFormat), labels[i].Name);
            }
        }

        return localization.ContactsFilterAll;
    }

    /// <summary>Finds the first label containing <paramref name="roomId"/>.</summary>
    public static bool TryFindPrimaryLabel(
        Guid roomId,
        IReadOnlyList<ConversationLabelItem> labels,
        out int colorIndex,
        out string labelName)
    {
        for (int i = 0; i < labels.Count; i++)
        {
            ConversationLabelItem label = labels[i];
            for (int j = 0; j < label.RoomIds.Count; j++)
            {
                if (label.RoomIds[j] == roomId)
                {
                    colorIndex = label.ColorIndex;
                    labelName = label.Name;
                    return true;
                }
            }
        }

        colorIndex = 0;
        labelName = string.Empty;
        return false;
    }
}
