// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>
/// Value signature of every input the Contacts projections read outside their own friend/request snapshot:
/// channel rooms (identity, title, member count, avatar, activity order), direct-room peers, personal labels,
/// and the current minute (relative request timestamps). A plain message changes none of these unless it
/// reorders channels, so the sidebar refresh can skip rebuilding Contacts. The value is 32-bit; a collision
/// (about 2^-32 per refresh) merely delays one rebuild until the next input change and is accepted.
/// </summary>
internal static class ContactsInputSignature
{
    private static readonly Comparison<ConversationRoomItem> s_byActivityDescending = static (a, b) =>
    {
        int byActivity = b.LastActivityAtUtc.CompareTo(a.LastActivityAtUtc);
        return byActivity != 0 ? byActivity : a.RoomId.CompareTo(b.RoomId);
    };

    /// <summary>Computes the signature for the given rooms, labels and clock.</summary>
    public static int Compute(
        IReadOnlyList<ConversationRoomItem> rooms,
        IReadOnlyList<ConversationLabelOptionViewModel> labels,
        DateTimeOffset nowUtc)
    {
        List<ConversationRoomItem> channels = [];
        int directSum = 0;
        int directCount = 0;
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem r = rooms[i];
            if (r.Kind == ConversationKind.Direct)
            {
                directSum = unchecked(directSum + HashCode.Combine(r.RoomId, r.PeerMemberId));
                directCount++;
            }
            else if (r.Section == WorkspaceSection.InternalChat
                && r.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel)
            {
                channels.Add(r);
            }
        }

        channels.Sort(s_byActivityDescending);

        HashCode hash = default;
        hash.Add(channels.Count);
        for (int i = 0; i < channels.Count; i++)
        {
            ConversationRoomItem c = channels[i];
            hash.Add(c.RoomId);
            hash.Add(c.Title);
            hash.Add(c.MemberCount);
            hash.Add(c.AvatarColorIndex);
            hash.Add(c.AvatarObjectId);
            hash.Add(c.AvatarBytes is not null);
        }

        hash.Add(directCount);
        hash.Add(directSum);

        hash.Add(labels.Count);
        for (int i = 0; i < labels.Count; i++)
        {
            ConversationLabelOptionViewModel l = labels[i];
            hash.Add(l.LabelId);
            hash.Add(l.Name);
            hash.Add(l.ColorIndex);
            hash.Add(l.SortOrder);
            hash.Add(l.RoomIds.Count);
            for (int j = 0; j < l.RoomIds.Count; j++)
            {
                hash.Add(l.RoomIds[j]);
            }
        }

        hash.Add(nowUtc.UtcTicks / TimeSpan.TicksPerMinute);
        return hash.ToHashCode();
    }
}
