// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Operations;

/// <summary>Conversation, group, directory, rich-messaging, and VoIP operations executed by a connector.</summary>
public enum ChannelWorkspaceOperationKind : byte
{
    /// <summary>Upload and send an original uncompressed HD photo.</summary>
    SendOriginalPhoto = 1,

    /// <summary>Send a video message by URL and metadata.</summary>
    SendVideo = 2,

    /// <summary>Parse link preview metadata for a URL.</summary>
    ParseLink = 3,

    /// <summary>Send a link message with preview metadata.</summary>
    SendLink = 4,

    /// <summary>Send a contact card.</summary>
    SendContactCard = 5,

    /// <summary>Send a bank account card.</summary>
    SendBankCard = 6,

    /// <summary>Forward a message or sticker to a target thread.</summary>
    ForwardMessage = 7,

    /// <summary>Send a sticker by sticker ID, category ID, and type.</summary>
    SendSticker = 8,

    /// <summary>List sticker store packs.</summary>
    ListStickerPacks = 9,

    /// <summary>List sticker items in a pack.</summary>
    ListStickerItems = 10,

    /// <summary>Search stickers by keyword.</summary>
    SearchStickers = 11,

    /// <summary>List suggested sticker keywords.</summary>
    ListStickerKeywords = 12,

    /// <summary>List Giphy categories.</summary>
    ListGiphyCategories = 13,

    /// <summary>List Giphy dictionaries.</summary>
    ListGiphyDictionaries = 14,

    /// <summary>List trending Giphy GIFs.</summary>
    ListGiphyTrending = 15,

    /// <summary>Search Giphy GIFs by keyword.</summary>
    SearchGiphyGifs = 16,

    /// <summary>List Tenor sticker mappings.</summary>
    ListTenorStickers = 17,

    /// <summary>Pin a message in a conversation.</summary>
    PinMessage = 18,

    /// <summary>Unpin a pinned message topic in a conversation.</summary>
    UnpinMessage = 19,

    /// <summary>List pinned message topics in a conversation.</summary>
    ListPinnedMessages = 20,

    /// <summary>Pin a group message using the legacy group pin endpoint.</summary>
    PinGroupMessage = 21,

    /// <summary>Create a reminder in a conversation.</summary>
    CreateReminder = 22,

    /// <summary>Edit an existing reminder.</summary>
    EditReminder = 23,

    /// <summary>Remove a reminder.</summary>
    RemoveReminder = 24,

    /// <summary>Get a single reminder by ID.</summary>
    GetReminder = 25,

    /// <summary>List reminders in a conversation.</summary>
    ListReminders = 26,

    /// <summary>Get participant responses to a reminder.</summary>
    GetReminderResponses = 27,

    /// <summary>Create a note on the group board.</summary>
    CreateGroupNote = 28,

    /// <summary>Edit a note on the group board.</summary>
    EditGroupNote = 29,

    /// <summary>List items on the group board.</summary>
    ListGroupBoard = 30,

    /// <summary>Add options to an existing group poll.</summary>
    AddPollOptions = 31,

    /// <summary>Share a group poll to the group.</summary>
    SharePoll = 32,

    /// <summary>List archived conversations.</summary>
    ListArchivedChats = 33,

    /// <summary>Archive or unarchive a conversation.</summary>
    SetArchivedChat = 34,

    /// <summary>List conversations with auto-delete enabled.</summary>
    ListAutoDeleteChats = 35,

    /// <summary>List auto-delete chat entries using the legacy endpoint.</summary>
    GetAutoDeleteChat = 36,

    /// <summary>Update auto-delete TTL for a conversation.</summary>
    UpdateAutoDeleteChat = 37,

    /// <summary>List hidden conversations.</summary>
    ListHiddenConversations = 38,

    /// <summary>Hide or unhide a conversation.</summary>
    SetHiddenConversation = 39,

    /// <summary>Update the hidden-conversation PIN.</summary>
    UpdateHiddenPin = 40,

    /// <summary>Reset the hidden-conversation PIN.</summary>
    ResetHiddenPin = 41,

    /// <summary>Delete a message for the connected account only.</summary>
    DeleteMessageForMe = 42,

    /// <summary>Delete conversation history up to a message.</summary>
    DeleteConversationHistory = 43,

    /// <summary>Request a Cloud Sync message snapshot.</summary>
    RequestMessageSync = 44,

    /// <summary>Confirm a Cloud Sync message snapshot.</summary>
    ConfirmMessageSync = 45,

    /// <summary>Cancel a Cloud Sync message snapshot.</summary>
    CancelMessageSync = 46,

    /// <summary>Delete a Cloud Sync message snapshot.</summary>
    DeleteMessageSyncSnapshot = 47,

    /// <summary>Send a Cloud Sync V2 query request.</summary>
    SendSyncV2Request = 48,

    /// <summary>Wake a Cloud Sync V2 session.</summary>
    WakeSyncV2Session = 49,

    /// <summary>Dispose a Cloud Sync V2 session.</summary>
    DisposeSyncV2Session = 50,

    /// <summary>Fetch detailed info for the current group.</summary>
    GetGroupInfo = 51,

    /// <summary>Fetch detailed info for multiple groups.</summary>
    GetGroupInfos = 52,

    /// <summary>List members of the current group.</summary>
    ListGroupMembers = 53,

    /// <summary>Create a new group.</summary>
    CreateGroup = 54,

    /// <summary>Rename the current group.</summary>
    ChangeGroupName = 55,

    /// <summary>Change the current group's avatar from an Nx storage object.</summary>
    ChangeGroupAvatar = 56,

    /// <summary>Update group settings.</summary>
    UpdateGroupSettings = 57,

    /// <summary>Leave the current group.</summary>
    LeaveGroup = 58,

    /// <summary>Leave the current group silently.</summary>
    LeaveGroupSilently = 59,

    /// <summary>Disperse (disband) the current group.</summary>
    DisperseGroup = 60,

    /// <summary>Add users to the current group.</summary>
    AddUsersToGroup = 61,

    /// <summary>Invite a user to multiple groups.</summary>
    InviteUserToGroups = 62,

    /// <summary>Remove users from the current group.</summary>
    RemoveUsersFromGroup = 63,

    /// <summary>Kick a single member from the current group.</summary>
    KickGroupMember = 64,

    /// <summary>Promote a member to group admin.</summary>
    PromoteGroupAdmin = 65,

    /// <summary>Remove group deputy/admin role from members.</summary>
    RemoveGroupDeputy = 66,

    /// <summary>Transfer group ownership to another member.</summary>
    ChangeGroupOwner = 67,

    /// <summary>List pending join requests for the current group.</summary>
    ListPendingGroupMembers = 68,

    /// <summary>Approve or reject pending join requests.</summary>
    ReviewJoinRequests = 69,

    /// <summary>List blocked members of the current group.</summary>
    ListGroupBlockedMembers = 70,

    /// <summary>Block members in the current group.</summary>
    AddGroupBlockedMembers = 71,

    /// <summary>Unblock members in the current group.</summary>
    RemoveGroupBlockedMembers = 72,

    /// <summary>Get the group's invite link details.</summary>
    GetGroupLinkDetail = 73,

    /// <summary>Enable the group's invite link.</summary>
    EnableGroupLink = 74,

    /// <summary>Disable the group's invite link.</summary>
    DisableGroupLink = 75,

    /// <summary>Inspect a group by its invite link.</summary>
    GetGroupLinkInfo = 76,

    /// <summary>Join a group via invite link.</summary>
    JoinGroupViaLink = 77,

    /// <summary>List received group invite-box invitations.</summary>
    ListGroupInviteBox = 78,

    /// <summary>Get details for a group invite-box invitation.</summary>
    GetGroupInviteBoxInfo = 79,

    /// <summary>Accept and join a group from the invite box.</summary>
    JoinGroupInviteBox = 80,

    /// <summary>Delete or block group invite-box invitations.</summary>
    DeleteGroupInviteBox = 81,

    /// <summary>List all friends on the account.</summary>
    ListAllFriends = 82,

    /// <summary>List close friends on the account.</summary>
    ListCloseFriends = 83,

    /// <summary>List sent friend requests.</summary>
    ListSentFriendRequests = 84,

    /// <summary>List friend recommendations.</summary>
    ListFriendRecommendations = 85,

    /// <summary>Check friendship status with a user.</summary>
    GetFriendRequestStatus = 86,

    /// <summary>Fetch V2 profiles for a list of user IDs.</summary>
    GetFriendProfilesV2 = 87,

    /// <summary>Fetch mini profiles for a list of user IDs.</summary>
    GetMiniProfiles = 88,

    /// <summary>List shared/related groups with given friend IDs.</summary>
    GetRelatedFriendGroups = 89,

    /// <summary>Find a user by Zalo username.</summary>
    FindUserByUsername = 90,

    /// <summary>Get the QR URL for a single user.</summary>
    GetUserQr = 91,

    /// <summary>Get QR URLs for multiple users.</summary>
    GetUserQrUrls = 92,

    /// <summary>Get a user's last online timestamp.</summary>
    GetUserLastOnline = 93,

    /// <summary>List currently online friends.</summary>
    ListFriendOnlines = 94,

    /// <summary>List friend aliases.</summary>
    ListFriendAliases = 95,

    /// <summary>Set or change a friend's alias.</summary>
    ChangeFriendAlias = 96,

    /// <summary>Remove a friend's alias.</summary>
    RemoveFriendAlias = 97,

    /// <summary>Remove a friend.</summary>
    RemoveFriend = 98,

    /// <summary>Block a user.</summary>
    BlockUser = 99,

    /// <summary>Unblock a user.</summary>
    UnblockUser = 100,

    /// <summary>Block or unblock a user from viewing feed.</summary>
    BlockViewFeed = 101,

    /// <summary>Resolve ZNoise IDs.</summary>
    ResolveZNoiseIds = 102,

    /// <summary>Encrypt global IDs.</summary>
    EncryptGlobalIds = 103,

    /// <summary>Decrypt global IDs.</summary>
    DecryptGlobalIds = 104,

    /// <summary>Request an outbound VoIP call.</summary>
    RequestVoipCall = 105,

    /// <summary>Acknowledge ringing for an incoming VoIP call.</summary>
    RingVoipCall = 106,

    /// <summary>Cancel an outbound VoIP call.</summary>
    CancelVoipCall = 107,

    /// <summary>End an active VoIP call.</summary>
    EndVoipCall = 108,

    /// <summary>Send a raw VoIP signaling command.</summary>
    SendVoipSignal = 109,
}
