// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Labels;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Polls;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Identity.Members;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;

namespace Nx.Shell.Services.Session;

/// <summary>
/// Maps wire snapshots from <see cref="Nx.Socket"/> into client UI models.
/// </summary>
internal static class WorkspaceModelMapper
{
    public static StoredMessage MapStoredMessage(
        ChatMessageSnapshot s,
        Guid currentMemberId,
        string currentDisplayName,
        LocalizationService loc)
        => new(MapMessage(s, currentMemberId, currentDisplayName, loc), s.ModSeq);

    public static ChatMessageItem MapMessage(
        ChatMessageSnapshot s,
        Guid currentMemberId,
        string currentDisplayName,
        LocalizationService loc)
    {
        bool isMine = s.SenderId == currentMemberId;
        // One source for every mention flag; a recalled message is redacted, so nothing about it mentions anyone.
        IReadOnlyList<Guid> mentionedIds = s.IsRecalled ? [] : [.. s.MentionIds];
        bool mentionAll = !s.IsRecalled && s.MentionAll;
        bool mentionsMeDirectly = mentionedIds.Contains(currentMemberId);
        bool mentionsMe = mentionsMeDirectly || mentionAll;

        string senderName = isMine ? currentDisplayName : RoomPreviewText.SenderName(s.SenderId, s.SenderErased, loc);
        bool isHistoryCleared = s.Kind == MessageKind.System && s.Body == RoomSystemEventCodes.HistoryCleared;

        return new ChatMessageItem
        {
            MessageId = s.MessageId,
            RoomId = s.RoomId,
            RoomSeq = s.RoomSeq,
            ClientMessageId = s.ClientMessageId,
            SenderId = s.SenderId,
            SenderName = senderName,
            SenderColorIndex = AvatarPalette.FromId(s.SenderId),
            IsSenderErased = !isMine && s.SenderErased,
            IsMine = isMine,
            IsSystem = s.Kind == MessageKind.System,
            IsDueReminder = s.Kind == MessageKind.System && s.Body == RoomSystemEventCodes.ReminderDue,
            IsHistoryCleared = isHistoryCleared,
            Body = s.IsRecalled ? string.Empty
                : isHistoryCleared ? loc.Format("SystemEventHistoryCleared", senderName)
                : s.Kind == MessageKind.System ? SystemEventText(s.Body, loc)
                : s.Body,
            QuoteReply = s.ReplyToMessageId == Guid.Empty
                ? null
                : new QuoteReplyPreview(
                    s.ReplyToMessageId,
                    loc.Get("QuoteOriginalAuthorFallback"),
                    loc.Get("QuoteOriginalSnippetFallback")),
            MentionsMe = mentionsMe,
            MentionedMemberIds = mentionedIds,
            MentionAll = mentionAll,
            MentionsMeDirectly = mentionsMeDirectly,
            IsEdited = s.EditedAtUnixMs > 0,
            ModSeq = s.ModSeq,
            IsRecalled = s.IsRecalled,
            IsPinned = s.IsPinned,
            Poll = s.IsRecalled || s.Poll is null ? null : MapPoll(s.Poll),
            RemovedFile = s.IsRecalled ? RemovedFileKind.None : s.RemovedFile,
            RemovedFileObjectId = s.IsRecalled || s.RemovedFile == RemovedFileKind.None ? Guid.Empty : s.AttachmentObjectId,
            Attachment = s.AttachmentObjectId == Guid.Empty || s.IsRecalled || s.RemovedFile != RemovedFileKind.None
                ? null
                : ChatAttachmentPreview.Create(
                    s.AttachmentObjectId,
                    s.AttachmentFileName,
                    s.AttachmentContentType,
                    s.AttachmentSizeBytes,
                    imageBytes: null,
                    s.AttachmentWidth,
                    s.AttachmentHeight),
            DeliveryState = MessageDeliveryState.Seen,
            CreatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(s.CreatedAtUnixMs),
            ExpiresAtUtc = s.ExpiresAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(s.ExpiresAtUnixMs) : null,
            Reactions = MapReactions(s.Reactions, currentMemberId),
        };
    }

    // A system message carries a code, never a sentence or a name; an unknown one is said in general words.
    private static string SystemEventText(string code, LocalizationService loc) => loc.Get(code switch
    {
        RoomSystemEventCodes.AdministratorAppointedOwner => "SystemEventOwnerAppointed",
        RoomSystemEventCodes.AdministratorRemovedOwner => "SystemEventOwnerRemoved",
        RoomSystemEventCodes.AdministratorAddedMembers => "SystemEventMembersAdded",
        RoomSystemEventCodes.AdministratorRemovedMember => "SystemEventMemberRemoved",
        RoomSystemEventCodes.AdministratorClosedRoom => "SystemEventRoomClosed",
        RoomSystemEventCodes.AdministratorReopenedRoom => "SystemEventRoomReopened",
        RoomSystemEventCodes.ReminderDue => "SystemEventReminderDue",
        _ => "SystemEventRoomChanged",
    });

    public static PollItem MapPoll(ChatPollSnapshot s)
        => new()
        {
            Options = s.Options,
            Counts = s.Counts,
            VoterCount = s.VoterCount,
            Multiple = s.Multiple,
            Anonymous = s.Anonymous,
            ClosesAtUtc = s.ClosesAtUnixMs == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(s.ClosesAtUnixMs),
            ClosedAtUtc = s.ClosedAtUnixMs == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(s.ClosedAtUnixMs),
            Version = s.Version,
            ViewerMask = s.ViewerMask,
        };

    private static List<ReactionSummaryItem> MapReactions(IReadOnlyList<ChatReactionSnapshot>? reactions, Guid currentMemberId)
    {
        List<ReactionSummaryItem> chips = [];
        if (reactions is null)
        {
            return chips;
        }

        for (int i = 0; i < reactions.Count; i++)
        {
            ChatReactionSnapshot r = reactions[i];
            if (r.Count <= 0)
            {
                continue;
            }

            bool mine = r.ReactedByMe;
            for (int j = 0; !mine && j < r.ReactorIds.Count; j++)
            {
                mine = r.ReactorIds[j] == currentMemberId;
            }

            chips.Add(new ReactionSummaryItem(r.Emoji, r.Count, mine) { ReactorIds = r.ReactorIds });
        }

        return chips;
    }

    public static ConversationRoomItem MapMutualGroup(MutualGroupSnapshot g, DateTimeOffset nowUtc)
        => new()
        {
            RoomId = g.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = MapRoomKind(g.Kind),
            Title = g.Name,
            AvatarObjectId = g.AvatarObjectId,
            AvatarColorIndex = AvatarPalette.FromId(g.RoomId),
            MemberCount = g.MemberCount,
            LastActivityAtUtc = nowUtc,
        };

    private static ConversationKind MapRoomKind(RoomKind kind) => kind switch
    {
        RoomKind.Direct => ConversationKind.Direct,
        RoomKind.PublicChannel => ConversationKind.PublicChannel,
        RoomKind.PrivateChannel => ConversationKind.PrivateChannel,
        _ => ConversationKind.Direct,
    };

    public static ConversationRoomItem MapRoomSummary(
        ChatRoomSummarySnapshot s,
        Guid currentMemberId,
        LocalizationService loc,
        DateTimeOffset nowUtc)
    {
        // Without a visible message there is no preview; the server still gives the time the room sorts by.
        bool hasLastMessage = s.LastMessageSeq > 0;
        ConversationKind kind = MapRoomKind(s.Kind);

        string title = s.Kind == RoomKind.Direct && string.IsNullOrWhiteSpace(s.Name)
            ? loc.Format("FallbackMemberNameFormat", s.PeerMemberId.ToString("N")[..6])
            : s.Name;

        return new ConversationRoomItem
        {
            RoomId = s.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = kind,
            Title = title,
            Topic = s.Topic,
            PeerMemberId = s.PeerMemberId,
            AvatarObjectId = s.AvatarObjectId,
            AvatarColorIndex = AvatarPalette.FromId(s.RoomId),
            IsPinned = s.IsPinned,
            IsMuted = MuteTimestampCodec.FromWireUnixMs(s.MutedUntilUnixMs) is { } mutedUntil && mutedUntil > nowUtc,
            MutedUntilUtc = MuteTimestampCodec.FromWireUnixMs(s.MutedUntilUnixMs),
            NotifyLevel = s.NotifyLevel,
            IsSharingBlocked = s.IsSharingBlocked,
            IsClosed = s.IsClosed,
            IsHidden = s.IsHidden,
            MyRole = s.MyRole,
            MemberPermissions = s.MemberPermissions,
            HighlightAdminMessages = s.HighlightAdminMessages,
            AllowNewMemberHistory = s.AllowNewMemberHistory,
            DisappearingSeconds = s.DisappearingSeconds,
            PinnedMessageId = s.PinnedMessageId == Guid.Empty ? null : s.PinnedMessageId,
            PinnedMessagePreview = string.IsNullOrEmpty(s.PinnedMessagePreview) ? null : s.PinnedMessagePreview,
            LastSeq = s.LastSeq,
            LastReadSeq = s.LastReadSeq,
            UnreadCount = s.UnreadCountCapped,
            MentionCount = s.MentionCount + s.AllMentionCountCapped,
            MemberCount = s.MemberCount,
            ManagedUnitKind = s.ManagedUnitKind,
            LastMessageSenderPrefix = hasLastMessage
                ? RoomPreviewText.SenderPrefix(
                    s.LastMessageSenderId == currentMemberId,
                    RoomPreviewText.SenderName(s.LastMessageSenderId, s.IsLastMessageSenderErased, loc),
                    loc)
                : string.Empty,
            LastMessageSenderId = s.LastMessageSenderId,
            IsLastMessageSenderErased = s.IsLastMessageSenderErased,
            LastMessageSeq = s.LastMessageSeq,
            LastMessageExpiresAtUtc = s.LastMessageExpiresAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(s.LastMessageExpiresAtUnixMs) : null,
            IsLastMessageFileRemoved = hasLastMessage
                && s.LastMessageAttachment is LastMessageAttachmentKind.RemovedPicture or LastMessageAttachmentKind.RemovedFile,
            LastMessagePreview = hasLastMessage
                ? RoomPreviewText.Body(s.IsLastMessageRecalled, s.LastMessagePreview, s.LastMessageAttachment, externalChannel: null, loc)
                : string.Empty,
            LastActivityAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(s.LastActivityAtUnixMs),
        };
    }

    public static ConversationMemberItem MapRoomMember(RoomMemberSnapshot m, LocalizationService loc)
    {
        string roleLabel = m.Role switch
        {
            RoomMemberRole.Owner => loc.Get("RoleOwnerLabel"),
            RoomMemberRole.Moderator => loc.Get("RoleModeratorLabel"),
            RoomMemberRole.Member or _ => loc.Get("RoleMemberLabel"),
        };

        return new ConversationMemberItem
        {
            MemberId = m.MemberId,
            DisplayName = m.DisplayName,
            Role = m.Role,
            RoleLabel = roleLabel,
            AvatarColorIndex = AvatarPalette.FromId(m.MemberId),
            AvatarObjectId = m.AvatarObjectId,
        };
    }

    public static ConversationMemberItem MapDirectoryMember(OrganizationMemberSnapshot member)
        => new()
        {
            MemberId = member.MemberId,
            DisplayName = string.IsNullOrWhiteSpace(member.DisplayName) ? member.Email : member.DisplayName,
            RoleLabel = member.Email,
            AvatarColorIndex = AvatarPalette.FromId(member.MemberId),
        };

    public static IReadOnlyList<ConversationLabelItem> MapLabels(IReadOnlyList<ConversationLabelSnapshot> snapshots)
    {
        if (snapshots.Count == 0)
        {
            return [];
        }

        ConversationLabelItem[] items = new ConversationLabelItem[snapshots.Count];
        for (int i = 0; i < items.Length; i++)
        {
            items[i] = MapLabel(snapshots[i]);
        }

        return items;
    }

    public static ConversationLabelItem MapLabel(ConversationLabelSnapshot snapshot)
        => new()
        {
            LabelId = snapshot.LabelId,
            Name = snapshot.Name,
            ColorIndex = snapshot.ColorIndex,
            SortOrder = snapshot.SortOrder,
            RoomIds = snapshot.RoomIds,
        };

    public static MemberProfileModel MapProfile(
        MemberProfileSnapshot s,
        byte[]? avatarBytes,
        byte[]? coverBytes)
        => new()
        {
            MemberId = s.MemberId,
            DisplayName = s.DisplayName,
            Email = s.Email,
            PhoneNumber = s.PhoneNumber,
            BioDescription = s.BioDescription,
            Gender = s.Gender,
            BirthDay = s.BirthDay,
            BirthMonth = s.BirthMonth,
            BirthYear = s.BirthYear,
            AvatarObjectId = s.AvatarObjectId,
            CoverObjectId = s.CoverObjectId,
            AvatarBytes = avatarBytes,
            CoverBytes = coverBytes,
        };

    public static RoomBoardEntryItem MapBoardItem(RoomBoardItemSnapshot s)
        => new()
        {
            ItemId = s.ItemId,
            RoomId = s.RoomId,
            AuthorId = s.AuthorId,
            AuthorName = s.AuthorName,
            Kind = s.Kind,
            Title = s.Title,
            Content = s.Content,
            DueAtUtc = s.DueAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(s.DueAtUnixMs) : null,
            IsPinned = s.IsPinned,
            UpdatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(s.UpdatedAtUnixMs),
        };

    public static ContactsSnapshot MapContacts(SyncContactsOutcome outcome)
    {
        List<FriendContactItem> friends = new(outcome.Friends.Count);
        for (int i = 0; i < outcome.Friends.Count; i++)
        {
            FriendContactSnapshot f = outcome.Friends[i];
            friends.Add(new FriendContactItem
            {
                MemberId = f.MemberId,
                DisplayName = f.DisplayName,
                Email = f.Email,
                AvatarObjectId = f.AvatarObjectId,
                AvatarColorIndex = AvatarPalette.FromId(f.MemberId),
            });
        }

        List<FriendRequestItem> incoming = MapFriendRequests(outcome.IncomingRequests);
        List<FriendRequestItem> outgoing = MapFriendRequests(outcome.OutgoingRequests);

        List<RoomInvitationItem> invitations = new(outcome.RoomInvitations.Count);
        for (int i = 0; i < outcome.RoomInvitations.Count; i++)
        {
            RoomInvitationSnapshot inv = outcome.RoomInvitations[i];
            invitations.Add(new RoomInvitationItem
            {
                InvitationId = inv.InvitationId,
                RoomId = inv.RoomId,
                RoomName = inv.RoomName,
                MemberCount = inv.MemberCount,
                InviterMemberId = inv.InviterMemberId,
                InviterDisplayName = inv.InviterDisplayName,
                AvatarColorIndex = AvatarPalette.FromId(inv.RoomId),
                CreatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(inv.CreatedAtUnixMs),
            });
        }

        return new ContactsSnapshot
        {
            AllowStrangerMessages = outcome.AllowStrangerMessages,
            Friends = friends,
            IncomingRequests = incoming,
            OutgoingRequests = outgoing,
            RoomInvitations = invitations,
        };
    }

    private static List<FriendRequestItem> MapFriendRequests(IReadOnlyList<FriendRequestSnapshot> snapshots)
    {
        List<FriendRequestItem> list = new(snapshots.Count);
        for (int i = 0; i < snapshots.Count; i++)
        {
            FriendRequestSnapshot r = snapshots[i];
            list.Add(new FriendRequestItem
            {
                RequestId = r.RequestId,
                PeerMemberId = r.PeerMemberId,
                PeerDisplayName = r.PeerDisplayName,
                PeerEmail = r.PeerEmail,
                PeerAvatarObjectId = r.PeerAvatarObjectId,
                Greeting = r.Greeting,
                Source = r.Source,
                AvatarColorIndex = AvatarPalette.FromId(r.PeerMemberId),
                CreatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(r.CreatedAtUnixMs),
            });
        }

        return list;
    }
}
