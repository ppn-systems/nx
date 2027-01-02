// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Operations;
using Nx.UI.Core.Localization;

namespace Nx.UI.Core.Workspace.Omnichannel;

/// <summary>Grouping of workspace channel operations gated by <see cref="ChannelCapabilities"/>.</summary>
public enum ChannelToolCategory : byte
{
    /// <summary>Original photo, video, link cards, contact/bank cards, and forwarding.</summary>
    MediaAndRich = 1,

    /// <summary>Stickers, Giphy, and Tenor.</summary>
    StickersAndGifs = 2,

    /// <summary>Message pins and receipts.</summary>
    PinsAndReceipts = 3,

    /// <summary>Conversation reminders.</summary>
    Reminders = 4,

    /// <summary>Group board notes and items.</summary>
    GroupBoard = 5,

    /// <summary>Poll options and sharing.</summary>
    Polls = 6,

    /// <summary>Archived, hidden, auto-delete, history delete, and sync tools.</summary>
    ConversationTools = 7,

    /// <summary>Group creation, roster, roles, invite links, blocks, and settings.</summary>
    GroupManagement = 8,

    /// <summary>Friend directory, profiles, aliases, blocking, and QR lookups.</summary>
    FriendDirectory = 9,

    /// <summary>VoIP call signaling.</summary>
    VoipCalling = 10,

    /// <summary>Product catalogues.</summary>
    Catalogues = 11,
}

/// <summary>Descriptor of one workspace channel operation.</summary>
public sealed record ChannelWorkspaceOperationDescriptor(
    ChannelWorkspaceOperationKind Kind,
    ChannelToolCategory Category,
    string DisplayName,
    bool UsesTargetId = false,
    bool UsesSecondaryValue = false,
    bool UsesTextValue = false,
    bool UsesNumberValue = false,
    bool UsesSecondNumberValue = false,
    bool UsesFlagValue = false,
    bool UsesItems = false);

/// <summary>Capability-gated catalog of all <see cref="ChannelWorkspaceOperationKind"/> values.</summary>
public static class ChannelWorkspaceOperationCatalog
{
    private static readonly ChannelWorkspaceOperationDescriptor[] s_all =
    [
        new(ChannelWorkspaceOperationKind.SendOriginalPhoto, ChannelToolCategory.MediaAndRich, "SendOriginalPhoto", UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.SendVideo, ChannelToolCategory.MediaAndRich, "SendVideo", UsesTargetId: true, UsesSecondaryValue: true, UsesTextValue: true, UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.ParseLink, ChannelToolCategory.MediaAndRich, "ParseLink", UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.SendLink, ChannelToolCategory.MediaAndRich, "SendLink", UsesTargetId: true, UsesSecondaryValue: true, UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.SendContactCard, ChannelToolCategory.MediaAndRich, "SendContactCard", UsesTargetId: true, UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.SendBankCard, ChannelToolCategory.MediaAndRich, "SendBankCard", UsesTargetId: true, UsesSecondaryValue: true, UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.ForwardMessage, ChannelToolCategory.MediaAndRich, "ForwardMessage", UsesTargetId: true, UsesSecondaryValue: true, UsesTextValue: true, UsesFlagValue: true, UsesItems: true),

        new(ChannelWorkspaceOperationKind.SendSticker, ChannelToolCategory.StickersAndGifs, "SendSticker", UsesNumberValue: true, UsesSecondNumberValue: true, UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.ListStickerPacks, ChannelToolCategory.StickersAndGifs, "ListStickerPacks"),
        new(ChannelWorkspaceOperationKind.ListStickerItems, ChannelToolCategory.StickersAndGifs, "ListStickerItems", UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.SearchStickers, ChannelToolCategory.StickersAndGifs, "SearchStickers", UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.ListStickerKeywords, ChannelToolCategory.StickersAndGifs, "ListStickerKeywords"),
        new(ChannelWorkspaceOperationKind.ListGiphyCategories, ChannelToolCategory.StickersAndGifs, "ListGiphyCategories"),
        new(ChannelWorkspaceOperationKind.ListGiphyDictionaries, ChannelToolCategory.StickersAndGifs, "ListGiphyDictionaries"),
        new(ChannelWorkspaceOperationKind.ListGiphyTrending, ChannelToolCategory.StickersAndGifs, "ListGiphyTrending", UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.SearchGiphyGifs, ChannelToolCategory.StickersAndGifs, "SearchGiphyGifs", UsesTextValue: true, UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.ListTenorStickers, ChannelToolCategory.StickersAndGifs, "ListTenorStickers"),

        new(ChannelWorkspaceOperationKind.PinMessage, ChannelToolCategory.PinsAndReceipts, "PinMessage", UsesTargetId: true, UsesSecondaryValue: true),
        new(ChannelWorkspaceOperationKind.UnpinMessage, ChannelToolCategory.PinsAndReceipts, "UnpinMessage", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.ListPinnedMessages, ChannelToolCategory.PinsAndReceipts, "ListPinnedMessages"),
        new(ChannelWorkspaceOperationKind.PinGroupMessage, ChannelToolCategory.PinsAndReceipts, "PinGroupMessage", UsesTargetId: true, UsesNumberValue: true),

        new(ChannelWorkspaceOperationKind.CreateReminder, ChannelToolCategory.Reminders, "CreateReminder", UsesTextValue: true, UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.EditReminder, ChannelToolCategory.Reminders, "EditReminder", UsesTargetId: true, UsesTextValue: true, UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.RemoveReminder, ChannelToolCategory.Reminders, "RemoveReminder", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.GetReminder, ChannelToolCategory.Reminders, "GetReminder", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.ListReminders, ChannelToolCategory.Reminders, "ListReminders"),
        new(ChannelWorkspaceOperationKind.GetReminderResponses, ChannelToolCategory.Reminders, "GetReminderResponses", UsesTargetId: true),

        new(ChannelWorkspaceOperationKind.CreateGroupNote, ChannelToolCategory.GroupBoard, "CreateGroupNote", UsesTextValue: true, UsesFlagValue: true),
        new(ChannelWorkspaceOperationKind.EditGroupNote, ChannelToolCategory.GroupBoard, "EditGroupNote", UsesTargetId: true, UsesTextValue: true, UsesFlagValue: true),
        new(ChannelWorkspaceOperationKind.ListGroupBoard, ChannelToolCategory.GroupBoard, "ListGroupBoard"),

        new(ChannelWorkspaceOperationKind.AddPollOptions, ChannelToolCategory.Polls, "AddPollOptions", UsesNumberValue: true, UsesItems: true),
        new(ChannelWorkspaceOperationKind.SharePoll, ChannelToolCategory.Polls, "SharePoll", UsesNumberValue: true),

        new(ChannelWorkspaceOperationKind.ListArchivedChats, ChannelToolCategory.ConversationTools, "ListArchivedChats"),
        new(ChannelWorkspaceOperationKind.SetArchivedChat, ChannelToolCategory.ConversationTools, "SetArchivedChat", UsesFlagValue: true),
        new(ChannelWorkspaceOperationKind.ListAutoDeleteChats, ChannelToolCategory.ConversationTools, "ListAutoDeleteChats"),
        new(ChannelWorkspaceOperationKind.GetAutoDeleteChat, ChannelToolCategory.ConversationTools, "GetAutoDeleteChat"),
        new(ChannelWorkspaceOperationKind.UpdateAutoDeleteChat, ChannelToolCategory.ConversationTools, "UpdateAutoDeleteChat", UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.ListHiddenConversations, ChannelToolCategory.ConversationTools, "ListHiddenConversations"),
        new(ChannelWorkspaceOperationKind.SetHiddenConversation, ChannelToolCategory.ConversationTools, "SetHiddenConversation", UsesFlagValue: true),
        new(ChannelWorkspaceOperationKind.UpdateHiddenPin, ChannelToolCategory.ConversationTools, "UpdateHiddenPin", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.ResetHiddenPin, ChannelToolCategory.ConversationTools, "ResetHiddenPin"),
        new(ChannelWorkspaceOperationKind.DeleteMessageForMe, ChannelToolCategory.ConversationTools, "DeleteMessageForMe", UsesTargetId: true, UsesSecondaryValue: true),
        new(ChannelWorkspaceOperationKind.DeleteConversationHistory, ChannelToolCategory.ConversationTools, "DeleteConversationHistory", UsesTargetId: true, UsesSecondaryValue: true, UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.RequestMessageSync, ChannelToolCategory.ConversationTools, "RequestMessageSync", UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.ConfirmMessageSync, ChannelToolCategory.ConversationTools, "ConfirmMessageSync", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.CancelMessageSync, ChannelToolCategory.ConversationTools, "CancelMessageSync", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.DeleteMessageSyncSnapshot, ChannelToolCategory.ConversationTools, "DeleteMessageSyncSnapshot", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.SendSyncV2Request, ChannelToolCategory.ConversationTools, "SendSyncV2Request", UsesNumberValue: true),
        new(ChannelWorkspaceOperationKind.WakeSyncV2Session, ChannelToolCategory.ConversationTools, "WakeSyncV2Session"),
        new(ChannelWorkspaceOperationKind.DisposeSyncV2Session, ChannelToolCategory.ConversationTools, "DisposeSyncV2Session"),

        new(ChannelWorkspaceOperationKind.GetGroupInfo, ChannelToolCategory.GroupManagement, "GetGroupInfo"),
        new(ChannelWorkspaceOperationKind.GetGroupInfos, ChannelToolCategory.GroupManagement, "GetGroupInfos", UsesItems: true),
        new(ChannelWorkspaceOperationKind.ListGroupMembers, ChannelToolCategory.GroupManagement, "ListGroupMembers"),
        new(ChannelWorkspaceOperationKind.CreateGroup, ChannelToolCategory.GroupManagement, "CreateGroup", UsesTextValue: true, UsesItems: true),
        new(ChannelWorkspaceOperationKind.ChangeGroupName, ChannelToolCategory.GroupManagement, "ChangeGroupName", UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.ChangeGroupAvatar, ChannelToolCategory.GroupManagement, "ChangeGroupAvatar"),
        new(ChannelWorkspaceOperationKind.UpdateGroupSettings, ChannelToolCategory.GroupManagement, "UpdateGroupSettings", UsesTargetId: true, UsesFlagValue: true),
        new(ChannelWorkspaceOperationKind.LeaveGroup, ChannelToolCategory.GroupManagement, "LeaveGroup"),
        new(ChannelWorkspaceOperationKind.LeaveGroupSilently, ChannelToolCategory.GroupManagement, "LeaveGroupSilently"),
        new(ChannelWorkspaceOperationKind.DisperseGroup, ChannelToolCategory.GroupManagement, "DisperseGroup"),
        new(ChannelWorkspaceOperationKind.AddUsersToGroup, ChannelToolCategory.GroupManagement, "AddUsersToGroup", UsesItems: true),
        new(ChannelWorkspaceOperationKind.InviteUserToGroups, ChannelToolCategory.GroupManagement, "InviteUserToGroups", UsesTargetId: true, UsesItems: true),
        new(ChannelWorkspaceOperationKind.RemoveUsersFromGroup, ChannelToolCategory.GroupManagement, "RemoveUsersFromGroup", UsesItems: true),
        new(ChannelWorkspaceOperationKind.KickGroupMember, ChannelToolCategory.GroupManagement, "KickGroupMember", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.PromoteGroupAdmin, ChannelToolCategory.GroupManagement, "PromoteGroupAdmin", UsesItems: true),
        new(ChannelWorkspaceOperationKind.RemoveGroupDeputy, ChannelToolCategory.GroupManagement, "RemoveGroupDeputy", UsesItems: true),
        new(ChannelWorkspaceOperationKind.ChangeGroupOwner, ChannelToolCategory.GroupManagement, "ChangeGroupOwner", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.ListPendingGroupMembers, ChannelToolCategory.GroupManagement, "ListPendingGroupMembers"),
        new(ChannelWorkspaceOperationKind.ReviewJoinRequests, ChannelToolCategory.GroupManagement, "ReviewJoinRequests", UsesFlagValue: true, UsesItems: true),
        new(ChannelWorkspaceOperationKind.ListGroupBlockedMembers, ChannelToolCategory.GroupManagement, "ListGroupBlockedMembers"),
        new(ChannelWorkspaceOperationKind.AddGroupBlockedMembers, ChannelToolCategory.GroupManagement, "AddGroupBlockedMembers", UsesItems: true),
        new(ChannelWorkspaceOperationKind.RemoveGroupBlockedMembers, ChannelToolCategory.GroupManagement, "RemoveGroupBlockedMembers", UsesItems: true),
        new(ChannelWorkspaceOperationKind.GetGroupLinkDetail, ChannelToolCategory.GroupManagement, "GetGroupLinkDetail"),
        new(ChannelWorkspaceOperationKind.EnableGroupLink, ChannelToolCategory.GroupManagement, "EnableGroupLink"),
        new(ChannelWorkspaceOperationKind.DisableGroupLink, ChannelToolCategory.GroupManagement, "DisableGroupLink"),
        new(ChannelWorkspaceOperationKind.GetGroupLinkInfo, ChannelToolCategory.GroupManagement, "GetGroupLinkInfo", UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.JoinGroupViaLink, ChannelToolCategory.GroupManagement, "JoinGroupViaLink", UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.ListGroupInviteBox, ChannelToolCategory.GroupManagement, "ListGroupInviteBox"),
        new(ChannelWorkspaceOperationKind.GetGroupInviteBoxInfo, ChannelToolCategory.GroupManagement, "GetGroupInviteBoxInfo", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.JoinGroupInviteBox, ChannelToolCategory.GroupManagement, "JoinGroupInviteBox", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.DeleteGroupInviteBox, ChannelToolCategory.GroupManagement, "DeleteGroupInviteBox", UsesItems: true),

        new(ChannelWorkspaceOperationKind.ListAllFriends, ChannelToolCategory.FriendDirectory, "ListAllFriends"),
        new(ChannelWorkspaceOperationKind.ListCloseFriends, ChannelToolCategory.FriendDirectory, "ListCloseFriends"),
        new(ChannelWorkspaceOperationKind.ListSentFriendRequests, ChannelToolCategory.FriendDirectory, "ListSentFriendRequests"),
        new(ChannelWorkspaceOperationKind.ListFriendRecommendations, ChannelToolCategory.FriendDirectory, "ListFriendRecommendations"),
        new(ChannelWorkspaceOperationKind.GetFriendRequestStatus, ChannelToolCategory.FriendDirectory, "GetFriendRequestStatus", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.GetFriendProfilesV2, ChannelToolCategory.FriendDirectory, "GetFriendProfilesV2", UsesItems: true),
        new(ChannelWorkspaceOperationKind.GetMiniProfiles, ChannelToolCategory.FriendDirectory, "GetMiniProfiles", UsesItems: true),
        new(ChannelWorkspaceOperationKind.GetRelatedFriendGroups, ChannelToolCategory.FriendDirectory, "GetRelatedFriendGroups", UsesItems: true),
        new(ChannelWorkspaceOperationKind.FindUserByUsername, ChannelToolCategory.FriendDirectory, "FindUserByUsername", UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.GetUserQr, ChannelToolCategory.FriendDirectory, "GetUserQr", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.GetUserQrUrls, ChannelToolCategory.FriendDirectory, "GetUserQrUrls", UsesItems: true),
        new(ChannelWorkspaceOperationKind.GetUserLastOnline, ChannelToolCategory.FriendDirectory, "GetUserLastOnline", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.ListFriendOnlines, ChannelToolCategory.FriendDirectory, "ListFriendOnlines"),
        new(ChannelWorkspaceOperationKind.ListFriendAliases, ChannelToolCategory.FriendDirectory, "ListFriendAliases"),
        new(ChannelWorkspaceOperationKind.ChangeFriendAlias, ChannelToolCategory.FriendDirectory, "ChangeFriendAlias", UsesTargetId: true, UsesTextValue: true),
        new(ChannelWorkspaceOperationKind.RemoveFriendAlias, ChannelToolCategory.FriendDirectory, "RemoveFriendAlias", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.RemoveFriend, ChannelToolCategory.FriendDirectory, "RemoveFriend", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.BlockUser, ChannelToolCategory.FriendDirectory, "BlockUser", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.UnblockUser, ChannelToolCategory.FriendDirectory, "UnblockUser", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.BlockViewFeed, ChannelToolCategory.FriendDirectory, "BlockViewFeed", UsesTargetId: true, UsesFlagValue: true),
        new(ChannelWorkspaceOperationKind.ResolveZNoiseIds, ChannelToolCategory.FriendDirectory, "ResolveZNoiseIds", UsesItems: true),
        new(ChannelWorkspaceOperationKind.EncryptGlobalIds, ChannelToolCategory.FriendDirectory, "EncryptGlobalIds", UsesItems: true),
        new(ChannelWorkspaceOperationKind.DecryptGlobalIds, ChannelToolCategory.FriendDirectory, "DecryptGlobalIds", UsesItems: true),

        new(ChannelWorkspaceOperationKind.RequestVoipCall, ChannelToolCategory.VoipCalling, "RequestVoipCall", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.RingVoipCall, ChannelToolCategory.VoipCalling, "RingVoipCall", UsesTargetId: true, UsesSecondaryValue: true),
        new(ChannelWorkspaceOperationKind.CancelVoipCall, ChannelToolCategory.VoipCalling, "CancelVoipCall", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.EndVoipCall, ChannelToolCategory.VoipCalling, "EndVoipCall", UsesTargetId: true),
        new(ChannelWorkspaceOperationKind.SendVoipSignal, ChannelToolCategory.VoipCalling, "SendVoipSignal", UsesTargetId: true, UsesTextValue: true, UsesNumberValue: true),
    ];

    /// <summary>Returns whether <paramref name="caps"/> enables <paramref name="category"/>.</summary>
    public static bool IsCategorySupported(ChannelCapabilities caps, ChannelToolCategory category)
    {
        System.ArgumentNullException.ThrowIfNull(caps);
        return category switch
        {
            ChannelToolCategory.MediaAndRich => caps.OriginalPhoto || caps.RichVideoAndLinks,
            ChannelToolCategory.StickersAndGifs => caps.StickersAndGifs,
            ChannelToolCategory.PinsAndReceipts => caps.MessagePinsAndReceipts,
            ChannelToolCategory.Reminders => caps.RemindersAndAutoReply,
            ChannelToolCategory.GroupBoard => caps.GroupBoard,
            ChannelToolCategory.Polls => caps.PollManagement,
            ChannelToolCategory.ConversationTools => caps.ConversationTools,
            ChannelToolCategory.GroupManagement => caps.GroupManagement,
            ChannelToolCategory.FriendDirectory => caps.FriendDirectory,
            ChannelToolCategory.VoipCalling => caps.VoipCalling,
            ChannelToolCategory.Catalogues => caps.CataloguesAndProducts,
            _ => false,
        };
    }

    /// <summary>Returns whether <paramref name="caps"/> supports at least one workspace tool category.</summary>
    public static bool SupportsAny(ChannelCapabilities caps)
    {
        System.ArgumentNullException.ThrowIfNull(caps);
        return caps.OriginalPhoto
               || caps.RichVideoAndLinks
               || caps.StickersAndGifs
               || caps.MessagePinsAndReceipts
               || caps.RemindersAndAutoReply
               || caps.GroupBoard
               || caps.PollManagement
               || caps.ConversationTools
               || caps.GroupManagement
               || caps.FriendDirectory
               || caps.VoipCalling
               || caps.CataloguesAndProducts;
    }

    /// <summary>Returns the operations supported by <paramref name="caps"/>.</summary>
    public static List<ChannelWorkspaceOperationDescriptor> ForCapabilities(ChannelCapabilities caps)
    {
        System.ArgumentNullException.ThrowIfNull(caps);
        List<ChannelWorkspaceOperationDescriptor> result = [];
        for (int i = 0; i < s_all.Length; i++)
        {
            ChannelWorkspaceOperationDescriptor op = s_all[i];
            if (IsCategorySupported(caps, op.Category))
            {
                if (op.Kind == ChannelWorkspaceOperationKind.SendOriginalPhoto && !caps.OriginalPhoto)
                {
                    continue;
                }

                if (op.Category == ChannelToolCategory.MediaAndRich && op.Kind != ChannelWorkspaceOperationKind.SendOriginalPhoto && !caps.RichVideoAndLinks)
                {
                    continue;
                }

                result.Add(op);
            }
        }

        return result;
    }

    /// <summary>Formats <paramref name="category"/> for display.</summary>
    public static string FormatCategory(ChannelToolCategory category, LocalizationService l)
    {
        System.ArgumentNullException.ThrowIfNull(l);
        return category switch
        {
            ChannelToolCategory.MediaAndRich => l.ChannelToolsCategoryMedia,
            ChannelToolCategory.StickersAndGifs => l.ChannelToolsCategoryStickers,
            ChannelToolCategory.PinsAndReceipts => l.ChannelToolsCategoryPins,
            ChannelToolCategory.Reminders => l.ChannelToolsCategoryReminders,
            ChannelToolCategory.GroupBoard => l.ChannelToolsCategoryBoard,
            ChannelToolCategory.Polls => l.ChannelToolsCategoryPolls,
            ChannelToolCategory.ConversationTools => l.ChannelToolsCategoryConversation,
            ChannelToolCategory.GroupManagement => l.ChannelToolsCategoryGroups,
            ChannelToolCategory.FriendDirectory => l.ChannelToolsCategoryFriends,
            ChannelToolCategory.VoipCalling => l.ChannelToolsCategoryVoip,
            ChannelToolCategory.Catalogues => l.ChannelToolsCategoryCatalogues,
            _ => category.ToString(),
        };
    }

    /// <summary>Formats <paramref name="state"/> for display.</summary>
    public static string FormatState(ChannelOperationState state, LocalizationService l)
    {
        System.ArgumentNullException.ThrowIfNull(l);
        return state switch
        {
            ChannelOperationState.Pending => l.ChannelToolsStatePending,
            ChannelOperationState.Succeeded => l.ChannelToolsStateSucceeded,
            ChannelOperationState.Failed => l.ChannelToolsStateFailed,
            ChannelOperationState.Expired => l.ChannelToolsStateExpired,
            _ => state.ToString(),
        };
    }

    /// <summary>Formats <paramref name="kind"/> for display.</summary>
    public static string FormatLiveSignal(ChannelLiveSignalKind kind, LocalizationService l)
    {
        System.ArgumentNullException.ThrowIfNull(l);
        return kind switch
        {
            ChannelLiveSignalKind.Typing => l.ChannelSignalTyping,
            ChannelLiveSignalKind.Delivered => l.ChannelSignalDelivered,
            ChannelLiveSignalKind.Seen => l.ChannelSignalSeen,
            ChannelLiveSignalKind.Voip => l.ChannelSignalVoip,
            ChannelLiveSignalKind.CloudSync => l.ChannelSignalCloudSync,
            ChannelLiveSignalKind.ConversationSync => l.ChannelSignalSync,
            ChannelLiveSignalKind.GroupChanged => l.ChannelSignalGroup,
            _ => kind.ToString(),
        };
    }
}
