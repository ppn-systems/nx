// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// Which facts of a room a write changed, as bits, so that a list asked for before the write takes only those from the
/// cache. Sequences, counts, preview and activity are not here: <see cref="RoomReload"/> combines them.
/// </summary>
internal static class RoomFacts
{
    private static readonly (Func<ConversationRoomItem, ConversationRoomItem, bool> Differs, Func<ConversationRoomItem, ConversationRoomItem, ConversationRoomItem> Take)[] s_fields =
    [
        Of(static r => r.Section, static (r, v) => r with { Section = v }),
        Of(static r => r.Kind, static (r, v) => r with { Kind = v }),
        Of(static r => r.ExternalChannel, static (r, v) => r with { ExternalChannel = v }),
        Of(static r => r.Title, static (r, v) => r with { Title = v }),
        Of(static r => r.ContactName, static (r, v) => r with { ContactName = v }),
        Of(static r => r.Topic, static (r, v) => r with { Topic = v }),
        Of(static r => r.AvatarColorIndex, static (r, v) => r with { AvatarColorIndex = v }),
        Of(static r => r.IsPinned, static (r, v) => r with { IsPinned = v }),
        Of(static r => r.IsMuted, static (r, v) => r with { IsMuted = v }),
        Of(static r => r.IsMarkedUnread, static (r, v) => r with { IsMarkedUnread = v }),
        Of(static r => r.IsOverseeReadOnly, static (r, v) => r with { IsOverseeReadOnly = v }),
        Of(static r => r.ManagedUnitKind, static (r, v) => r with { ManagedUnitKind = v }),
        Of(static r => r.MemberCount, static (r, v) => r with { MemberCount = v }),
        Of(static r => r.PinnedMessagePreview, static (r, v) => r with { PinnedMessagePreview = v }),
        Of(static r => r.PinnedMessageId, static (r, v) => r with { PinnedMessageId = v }),
        Of(static r => r.AssigneeMemberIds, static (r, v) => r with { AssigneeMemberIds = v }),
        Of(static r => r.AssigneeName, static (r, v) => r with { AssigneeName = v }),
        Of(static r => r.ChannelContactId, static (r, v) => r with { ChannelContactId = v }),
        Of(static r => r.ChannelAccountId, static (r, v) => r with { ChannelAccountId = v }),
        Of(static r => r.IsExternalSendUnavailable, static (r, v) => r with { IsExternalSendUnavailable = v }),
        Of(static r => r.IsGroup, static (r, v) => r with { IsGroup = v }),
        Of(static r => r.GroupMemberCount, static (r, v) => r with { GroupMemberCount = v }),
        Of(static r => r.ChannelTagIds, static (r, v) => r with { ChannelTagIds = v }),
        Of(static r => r.CustomerHandle, static (r, v) => r with { CustomerHandle = v }),
        Of(static r => r.ReplyDeadlineUtc, static (r, v) => r with { ReplyDeadlineUtc = v }),
        Of(static r => r.IsReplyRefusedAsLate, static (r, v) => r with { IsReplyRefusedAsLate = v }),
        Of(static r => r.PeerMemberId, static (r, v) => r with { PeerMemberId = v }),
        Of(static r => r.AvatarObjectId, static (r, v) => r with { AvatarObjectId = v }),
        Of(static r => r.AvatarBytes, static (r, v) => r with { AvatarBytes = v }),
        Of(static r => r.MutedUntilUtc, static (r, v) => r with { MutedUntilUtc = v }),
        Of(static r => r.IsHidden, static (r, v) => r with { IsHidden = v }),
        Of(static r => r.MyRole, static (r, v) => r with { MyRole = v }),
        Of(static r => r.MemberPermissions, static (r, v) => r with { MemberPermissions = v }),
        Of(static r => r.HighlightAdminMessages, static (r, v) => r with { HighlightAdminMessages = v }),
        Of(static r => r.AllowNewMemberHistory, static (r, v) => r with { AllowNewMemberHistory = v }),
        Of(static r => r.DisappearingSeconds, static (r, v) => r with { DisappearingSeconds = v }),
        Of(static r => r.IsStranger, static (r, v) => r with { IsStranger = v }),
        Of(static r => r.IsCustomerStranger, static (r, v) => r with { IsCustomerStranger = v }),
        Of(static r => r.NotifyLevel, static (r, v) => r with { NotifyLevel = v }),
        Of(static r => r.IsSharingBlocked, static (r, v) => r with { IsSharingBlocked = v }),
        Of(static r => r.IsClosed, static (r, v) => r with { IsClosed = v }),
        Of(static r => r.OpenDealStageId, static (r, v) => r with { OpenDealStageId = v }),
        Of(static r => r.TaskDueUtc, static (r, v) => r with { TaskDueUtc = v }),
        Of(static r => r.IsDeleted, static (r, v) => r with { IsDeleted = v }),
    ];

    public static ulong Changed(ConversationRoomItem before, ConversationRoomItem after)
    {
        ulong changed = 0;
        for (int i = 0; i < s_fields.Length; i++)
        {
            if (s_fields[i].Differs(before, after))
            {
                changed |= 1UL << i;
            }
        }

        return changed;
    }

    /// <summary><paramref name="room"/> with the <paramref name="changed"/> facts of <paramref name="source"/>.</summary>
    public static ConversationRoomItem Take(ConversationRoomItem room, ConversationRoomItem source, ulong changed)
    {
        for (int i = 0; i < s_fields.Length; i++)
        {
            if ((changed & (1UL << i)) != 0)
            {
                room = s_fields[i].Take(room, source);
            }
        }

        return room;
    }

    private static (Func<ConversationRoomItem, ConversationRoomItem, bool>, Func<ConversationRoomItem, ConversationRoomItem, ConversationRoomItem>) Of<T>(
        Func<ConversationRoomItem, T> get,
        Func<ConversationRoomItem, T, ConversationRoomItem> set)
        => ((a, b) => !EqualityComparer<T>.Default.Equals(get(a), get(b)), (room, source) => set(room, get(source)));
}
