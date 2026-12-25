// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat;

/// <summary>
/// Wire opcodes for the Nx internal chat module (<c>0x2000–0x2FFF</c>).
/// Development phase: values may change with their handlers, clients, tests and manifest in one PR; retired values are not reused in the same cycle.
/// </summary>
public static class ChatOpCode
{
    /// <summary>Client request to open or lazily create a 1-1 direct message room.</summary>
    public const ushort OpenDirectRoom = 0x2000;

    /// <summary>Server reply carrying the opened or created room summary metadata.</summary>
    public const ushort OpenRoomReply = 0x2001;

    /// <summary>Client request to create a public or private channel.</summary>
    public const ushort CreateChannel = 0x2002;

    /// <summary>Client request to join a public channel in the caller's organization.</summary>
    public const ushort JoinPublicChannel = 0x2004;

    /// <summary>Client request to add organization members to a channel.</summary>
    public const ushort AddRoomMembers = 0x2006;

    /// <summary>Client request to leave a channel.</summary>
    public const ushort LeaveRoom = 0x2008;

    /// <summary>Client request to send a message (or inline quote-reply) to a room.</summary>
    public const ushort SendMessage = 0x2010;

    /// <summary>Server reply acknowledging a durable message write with its assigned sequence.</summary>
    public const ushort SendMessageReply = 0x2011;

    /// <summary>Client request advancing the caller's monotonic read cursor in a room.</summary>
    public const ushort MarkRoomRead = 0x2012;

    /// <summary>Client request editing the text body of the caller's own message.</summary>
    public const ushort EditMessage = 0x2014;

    /// <summary>Client request recalling (tombstoning) a message and erasing its content.</summary>
    public const ushort RecallMessage = 0x2016;

    /// <summary>Client request synchronizing the caller's authoritative room list and unread state.</summary>
    public const ushort SyncRooms = 0x2020;

    /// <summary>Server reply carrying the member's room summaries.</summary>
    public const ushort SyncRoomsReply = 0x2021;

    /// <summary>Client request synchronizing room state changes since a modification sequence cursor.</summary>
    public const ushort SyncRoom = 0x2022;

    /// <summary>Server reply carrying state-based delta messages and current room head sequence.</summary>
    public const ushort SyncRoomReply = 0x2023;

    /// <summary>Client request fetching older room messages before a given sequence (keyset backfill).</summary>
    public const ushort GetRoomHistory = 0x2024;

    /// <summary>Server reply carrying an older page of room messages.</summary>
    public const ushort GetRoomHistoryReply = 0x2025;

    /// <summary>Client request synchronizing the caller's personal conversation labels.</summary>
    public const ushort SyncConversationLabels = 0x2030;

    /// <summary>Server reply carrying the caller's conversation labels.</summary>
    public const ushort SyncConversationLabelsReply = 0x2031;

    /// <summary>Client request creating or updating a personal conversation label.</summary>
    public const ushort UpsertConversationLabel = 0x2032;

    /// <summary>Server reply carrying the created or updated conversation label.</summary>
    public const ushort UpsertConversationLabelReply = 0x2033;

    /// <summary>Client request deleting a personal conversation label.</summary>
    public const ushort DeleteConversationLabel = 0x2034;

    /// <summary>Client request replacing the personal labels assigned to a room.</summary>
    public const ushort SetRoomConversationLabels = 0x2036;

    /// <summary>Client request listing members of a room.</summary>
    public const ushort ListRoomMembers = 0x2040;

    /// <summary>Server reply carrying the members of a room.</summary>
    public const ushort ListRoomMembersReply = 0x2041;

    /// <summary>Client request removing a member from a channel or group.</summary>
    public const ushort RemoveRoomMember = 0x2042;

    /// <summary>Client request promoting or demoting a member's role inside a room.</summary>
    public const ushort SetRoomMemberRole = 0x2044;

    /// <summary>Client request updating a room's name, topic, or S3 avatar object identifier.</summary>
    public const ushort UpdateRoomProfile = 0x2046;

    /// <summary>Client request updating room member permission flags, highlight policy, history policy, and disappearing interval.</summary>
    public const ushort UpdateRoomManagement = 0x2048;

    /// <summary>Client request deleting/archiving a group or channel.</summary>
    public const ushort DeleteRoom = 0x204A;

    /// <summary>Client request updating the caller's personal pin, mute, and hide state for a room.</summary>
    public const ushort SetRoomPreference = 0x204C;

    /// <summary>Client request clearing the caller's own visible history up to a sequence number.</summary>
    public const ushort ClearRoomHistory = 0x204E;

    /// <summary>Client request pinning or unpinning a message in a room.</summary>
    public const ushort SetMessagePinned = 0x2050;

    /// <summary>Client request searching messages inside a room with optional sender and date range filters.</summary>
    public const ushort SearchRoomMessages = 0x2052;

    /// <summary>Server reply carrying matching room messages.</summary>
    public const ushort SearchRoomMessagesReply = 0x2053;

    /// <summary>Client request listing mutual groups shared with a peer member.</summary>
    public const ushort ListMutualGroups = 0x2054;

    /// <summary>Server reply carrying mutual groups shared with a peer member.</summary>
    public const ushort ListMutualGroupsReply = 0x2055;

    /// <summary>Client request listing notes and reminders on a room's board.</summary>
    public const ushort ListRoomBoardItems = 0x2056;

    /// <summary>Server reply carrying a room's board items.</summary>
    public const ushort ListRoomBoardItemsReply = 0x2057;

    /// <summary>Client request creating or updating a note or reminder on a room's board.</summary>
    public const ushort UpsertRoomBoardItem = 0x2058;

    /// <summary>Server reply carrying the created or updated board item.</summary>
    public const ushort UpsertRoomBoardItemReply = 0x2059;

    /// <summary>Client request deleting a note or reminder from a room's board.</summary>
    public const ushort DeleteRoomBoardItem = 0x205A;

    /// <summary>Client request hiding one message for the caller only.</summary>
    public const ushort HideMessageForMe = 0x205C;

    /// <summary>Client request synchronizing personal contacts, friend requests, group invitations, and stranger privacy.</summary>
    public const ushort SyncContacts = 0x2060;

    /// <summary>Server reply carrying the member's contacts, friend requests, group invitations, and stranger privacy.</summary>
    public const ushort SyncContactsReply = 0x2061;

    /// <summary>Client request sending an intra-organization friend request with an optional greeting.</summary>
    public const ushort SendFriendRequest = 0x2062;

    /// <summary>Server reply confirming friend request creation or mutual auto-acceptance.</summary>
    public const ushort SendFriendRequestReply = 0x2063;

    /// <summary>Client request accepting or rejecting an incoming friend request.</summary>
    public const ushort RespondFriendRequest = 0x2064;

    /// <summary>Client request cancelling an outgoing pending friend request.</summary>
    public const ushort CancelFriendRequest = 0x2066;

    /// <summary>Client request removing an existing friend from the caller's contact list.</summary>
    public const ushort RemoveFriend = 0x2068;

    /// <summary>Client request inviting an organization colleague to join a group or channel.</summary>
    public const ushort SendRoomInvitation = 0x206A;

    /// <summary>Client request accepting or declining a pending group or channel invitation.</summary>
    public const ushort RespondRoomInvitation = 0x206C;

    /// <summary>Client request updating whether non-friend colleagues can send direct messages to the caller.</summary>
    public const ushort SetStrangerMessagingPrivacy = 0x206E;

    /// <summary>Client request listing non-member channels an auditor may review in read-only oversee mode.</summary>
    public const ushort ListOverseeRooms = 0x2070;

    /// <summary>Server reply carrying a page of rooms reviewable in oversee mode.</summary>
    public const ushort ListOverseeRoomsReply = 0x2071;

    /// <summary>Client request reading a page of one non-member channel's history in audited oversee mode.</summary>
    public const ushort ReadOverseeRoomHistory = 0x2072;

    /// <summary>Server reply carrying a page of oversee room history.</summary>
    public const ushort ReadOverseeRoomHistoryReply = 0x2073;

    /// <summary>Client request setting (or replacing) the caller's single reaction on a message.</summary>
    public const ushort SetReaction = 0x2074;

    /// <summary>Client request removing the caller's reaction from a message.</summary>
    public const ushort RemoveReaction = 0x2076;

    /// <summary>Client request announcing that the caller started or stopped typing in a room. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetTyping = 0x2080;

    /// <summary>Client request loading the other members' read positions for a room.</summary>
    public const ushort GetRoomReadStates = 0x2082;

    /// <summary>Server reply carrying the other members' read positions for a room.</summary>
    public const ushort GetRoomReadStatesReply = 0x2083;

    /// <summary>Client request updating the caller's per-room notification level.</summary>
    public const ushort SetRoomNotifyLevel = 0x2090;

    /// <summary>Client request turning the per-room "block sharing" deterrence flag on or off. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetRoomBlockSharing = 0x2092;

    /// <summary>Client request listing the organization's channels for administration.</summary>
    public const ushort ListAdministeredRooms = 0x20A0;

    /// <summary>Server reply carrying a page of channels for administration.</summary>
    public const ushort ListAdministeredRoomsReply = 0x20A1;

    /// <summary>Client request listing one channel's members for administration.</summary>
    public const ushort ListAdministeredRoomMembers = 0x20A2;

    /// <summary>Server reply carrying a page of one channel's members.</summary>
    public const ushort ListAdministeredRoomMembersReply = 0x20A3;

    /// <summary>Client request appointing or demoting a room owner as an administrator.</summary>
    public const ushort SetAdministeredRoomRole = 0x20A4;

    /// <summary>Client request adding members to a channel as an administrator.</summary>
    public const ushort AddAdministeredRoomMembers = 0x20A6;

    /// <summary>Client request removing a member from a channel as an administrator.</summary>
    public const ushort RemoveAdministeredRoomMember = 0x20A8;

    /// <summary>Client request closing or reopening a channel as an administrator.</summary>
    public const ushort SetRoomClosed = 0x20AA;

    /// <summary>Client request listing the public channels the member can find and join.</summary>
    public const ushort ListPublicChannels = 0x20AC;

    /// <summary>Server reply to <see cref="ListPublicChannels"/>.</summary>
    public const ushort ListPublicChannelsReply = 0x20AD;

    /// <summary>Client request clearing a history for every member, in a group or a direct chat. Replies with <c>MutationResult</c>.</summary>
    public const ushort ClearRoomHistoryForEveryone = 0x20AE;

    /// <summary>Client request creating a poll as a message.</summary>
    public const ushort CreatePoll = 0x20B2;

    /// <summary>Server reply to <see cref="CreatePoll"/>.</summary>
    public const ushort CreatePollReply = 0x20B3;

    /// <summary>Client request replacing or withdrawing the caller's vote.</summary>
    public const ushort VotePoll = 0x20B4;

    /// <summary>Server reply to <see cref="VotePoll"/>.</summary>
    public const ushort VotePollReply = 0x20B5;

    /// <summary>Client request closing a poll. Replies with <c>MutationResult</c>.</summary>
    public const ushort ClosePoll = 0x20B6;

    /// <summary>Client request reading the current state of held polls.</summary>
    public const ushort GetPolls = 0x20B8;

    /// <summary>Server reply to <see cref="GetPolls"/>.</summary>
    public const ushort GetPollsReply = 0x20B9;

    /// <summary>Client request listing who voted for an option.</summary>
    public const ushort ListPollVoters = 0x20BA;

    /// <summary>Server reply to <see cref="ListPollVoters"/>.</summary>
    public const ushort ListPollVotersReply = 0x20BB;

    /// <summary>Unsolicited server push of a poll's counts. An event below <c>0x2800</c>, beside the poll verbs.</summary>
    public const ushort PollChangedEvent = 0x20BC;

    /// <summary>Unsolicited server push delivering a committed room timeline change.</summary>
    public const ushort RoomTimelineEvent = 0x2800;

    /// <summary>Unsolicited server push notifying a member's devices of room-list or read-state changes.</summary>
    public const ushort RoomListChangedEvent = 0x2801;

    /// <summary>Unsolicited server push synchronizing updated personal conversation labels across devices.</summary>
    public const ushort ConversationLabelsChangedEvent = 0x2802;

    /// <summary>Unsolicited server push notifying a member of friend, request, invitation, or privacy changes.</summary>
    public const ushort ContactsChangedEvent = 0x2803;

    /// <summary>Unsolicited ephemeral server push telling room members that another member started or stopped typing.</summary>
    public const ushort RoomTypingEvent = 0x2804;

    /// <summary>Unsolicited server push telling members of a small room that another member advanced their read position.</summary>
    public const ushort RoomReadReceiptEvent = 0x2805;

    /// <summary>Unsolicited server push telling a room's members that who is in the room, or a role in it, changed.</summary>
    public const ushort RoomMembersChangedEvent = 0x2806;
}
