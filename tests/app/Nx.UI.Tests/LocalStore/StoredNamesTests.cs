// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>
/// The types of <c>LocalStoreJsonContext</c> are the format of the store on a device: a name that changes loses what is
/// stored without an error. A change of this list is a change of that format.
/// </summary>
public sealed class StoredNamesTests
{
    private static readonly string[] s_stored =
    [
        "ChannelFriendInviteItem.ClosedAtUtc", "ChannelFriendInviteItem.IsClosed", "ChannelFriendInviteItem.Note",
        "ChannelFriendInviteItem.RequestedAtUtc", "ChannelFriendInviteItem.State",
        "ChannelMentionWire.Length", "ChannelMentionWire.Offset", "ChannelMentionWire.ProviderUserId",
        "ChannelPollItem.Anonymous", "ChannelPollItem.ClosesAtUtc", "ChannelPollItem.CreatedByMemberId",
        "ChannelPollItem.IsClosed", "ChannelPollItem.IsOutdated", "ChannelPollItem.IsOwn",
        "ChannelPollItem.LastVoteAtUtc", "ChannelPollItem.LastVoteMemberId", "ChannelPollItem.Multiple",
        "ChannelPollItem.Options", "ChannelPollItem.OptionsCut", "ChannelPollItem.RefreshedAtUtc",
        "ChannelPollItem.ResultHidden", "ChannelPollItem.Version",
        "ChannelPollOptionItem.Chosen", "ChannelPollOptionItem.Text", "ChannelPollOptionItem.Votes",
        "ChatAttachmentPreview.ContentType", "ChatAttachmentPreview.FileName", "ChatAttachmentPreview.FileSizeLabel",
        "ChatAttachmentPreview.ImageBytes", "ChatAttachmentPreview.ImageHeight", "ChatAttachmentPreview.ImageWidth",
        "ChatAttachmentPreview.IsImage", "ChatAttachmentPreview.IsVideo", "ChatAttachmentPreview.ObjectId",
        "ChatAttachmentPreview.PreviewSummary", "ChatAttachmentPreview.PreviewTitle", "ChatAttachmentPreview.SizeBytes",
        "ChatMessageItem.Attachment", "ChatMessageItem.Body", "ChatMessageItem.ChangeSeq",
        "ChatMessageItem.ChannelPoll", "ChatMessageItem.ClientMessageId", "ChatMessageItem.CreatedAtUtc",
        "ChatMessageItem.DeliveryState", "ChatMessageItem.ExpiresAtUtc", "ChatMessageItem.FailureReason",
        "ChatMessageItem.FriendInvite", "ChatMessageItem.IsAgentSent", "ChatMessageItem.IsAwaitingPlatform",
        "ChatMessageItem.IsDueReminder", "ChatMessageItem.IsEdited", "ChatMessageItem.IsFromCustomer",
        "ChatMessageItem.IsHistoryCleared", "ChatMessageItem.IsInternalNote", "ChatMessageItem.IsKept",
        "ChatMessageItem.IsMine", "ChatMessageItem.IsPinned", "ChatMessageItem.IsRecalled",
        "ChatMessageItem.IsRefusalTransient", "ChatMessageItem.IsRefusedAsLate", "ChatMessageItem.IsSenderErased",
        "ChatMessageItem.IsSystem", "ChatMessageItem.IsWithdrawn", "ChatMessageItem.MentionAll",
        "ChatMessageItem.MentionedMemberIds", "ChatMessageItem.MentionsMe", "ChatMessageItem.MentionsMeDirectly",
        "ChatMessageItem.MessageId", "ChatMessageItem.ModSeq", "ChatMessageItem.Poll", "ChatMessageItem.QuoteReply",
        "ChatMessageItem.Reactions", "ChatMessageItem.RemovedFile", "ChatMessageItem.RemovedFileObjectId",
        "ChatMessageItem.RepliesToMe", "ChatMessageItem.RoomId", "ChatMessageItem.RoomSeq",
        "ChatMessageItem.SenderColorIndex", "ChatMessageItem.SenderId", "ChatMessageItem.SenderName",
        "ConversationLabelItem.ColorIndex", "ConversationLabelItem.LabelId", "ConversationLabelItem.Name",
        "ConversationLabelItem.RoomIds", "ConversationLabelItem.SortOrder",
        "ConversationMemberItem.AvatarBytes", "ConversationMemberItem.AvatarColorIndex",
        "ConversationMemberItem.AvatarObjectId", "ConversationMemberItem.DisplayName", "ConversationMemberItem.Email",
        "ConversationMemberItem.MemberId", "ConversationMemberItem.Role",
        "ConversationRoomItem.AllowNewMemberHistory", "ConversationRoomItem.AssigneeMemberIds",
        "ConversationRoomItem.AssigneeName", "ConversationRoomItem.AvatarBytes",
        "ConversationRoomItem.AvatarColorIndex", "ConversationRoomItem.AvatarObjectId",
        "ConversationRoomItem.BlocksSharing", "ConversationRoomItem.ContactName",
        "ConversationRoomItem.DisappearingSeconds", "ConversationRoomItem.ExternalChannel",
        "ConversationRoomItem.GroupMemberCount", "ConversationRoomItem.HighlightAdminMessages",
        "ConversationRoomItem.IsClosed", "ConversationRoomItem.IsCustomerStranger", "ConversationRoomItem.IsDeleted",
        "ConversationRoomItem.IsExternalSendUnavailable", "ConversationRoomItem.IsGroup",
        "ConversationRoomItem.IsHidden", "ConversationRoomItem.IsLastMessageFileRemoved",
        "ConversationRoomItem.IsLastMessageSenderErased", "ConversationRoomItem.IsMarkedUnread",
        "ConversationRoomItem.IsMuted", "ConversationRoomItem.IsOverseeReadOnly", "ConversationRoomItem.IsPinned",
        "ConversationRoomItem.IsReplyRefusedAsLate", "ConversationRoomItem.IsSharingBlocked",
        "ConversationRoomItem.IsStranger", "ConversationRoomItem.Kind", "ConversationRoomItem.LastActivityAtUtc",
        "ConversationRoomItem.LastMessageExpiresAtUtc", "ConversationRoomItem.LastMessagePreview",
        "ConversationRoomItem.LastMessageSenderId", "ConversationRoomItem.LastMessageSenderPrefix",
        "ConversationRoomItem.LastMessageSeq", "ConversationRoomItem.LastReadSeq", "ConversationRoomItem.LastSeq",
        "ConversationRoomItem.ManagedUnitKind", "ConversationRoomItem.MemberCount",
        "ConversationRoomItem.MemberPermissions", "ConversationRoomItem.MentionCount",
        "ConversationRoomItem.MutedUntilUtc", "ConversationRoomItem.MyRole", "ConversationRoomItem.NotifyLevel",
        "ConversationRoomItem.OmniChannelAccountId", "ConversationRoomItem.OmniContactId",
        "ConversationRoomItem.PeerMemberId", "ConversationRoomItem.PinnedMessageId",
        "ConversationRoomItem.PinnedMessagePreview", "ConversationRoomItem.ReplyDeadlineUtc",
        "ConversationRoomItem.RoomId", "ConversationRoomItem.Section", "ConversationRoomItem.Title",
        "ConversationRoomItem.Topic", "ConversationRoomItem.UnreadCount",
        "KeptMessage.ExpiresAtUnixMs", "KeptMessage.Message", "KeptMessage.Order", "KeptMessage.Row",
        "OutgoingMessage.Body", "OutgoingMessage.ChannelMentions", "OutgoingMessage.ClientMessageId",
        "OutgoingMessage.File", "OutgoingMessage.Forwarded", "OutgoingMessage.IsInternalNote",
        "OutgoingMessage.MentionAll", "OutgoingMessage.MentionIds", "OutgoingMessage.Preview", "OutgoingMessage.Quote",
        "OutgoingMessage.RoomId",
        "PickedMediaFile.ContentType", "PickedMediaFile.Data", "PickedMediaFile.FileName",
        "PickedMediaFile.ImageHeight", "PickedMediaFile.ImageWidth",
        "PollItem.Anonymous", "PollItem.ChoiceVersion", "PollItem.ClosedAtUtc", "PollItem.ClosesAtUtc",
        "PollItem.Counts", "PollItem.Multiple", "PollItem.Options", "PollItem.Version", "PollItem.ViewerMask",
        "PollItem.VoterCount",
        "QuoteReplyPreview.AuthorName", "QuoteReplyPreview.Snippet", "QuoteReplyPreview.TargetMessageId",
        "ReactionSummaryItem.Count", "ReactionSummaryItem.Emoji", "ReactionSummaryItem.ReactedByMe",
        "ReactionSummaryItem.ReactorIds",
        "RoomDraftState.Mode", "RoomDraftState.QuoteReply", "RoomDraftState.Text",
    ];

    [Fact]
    public void TheJsonNamesOfStoredRows_AreTheseAndNoOthers()
    {
        Type contextType = typeof(LocalWorkspaceStore).Assembly.GetType("Nx.UI.Storage.LocalStore.LocalStoreJsonContext", throwOnError: true)!;
        JsonSerializerContext context = (JsonSerializerContext)contextType.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        Queue<Type> left = new(contextType.GetCustomAttributesData()
            .Where(static a => a.AttributeType == typeof(JsonSerializableAttribute))
            .Select(static a => (Type)a.ConstructorArguments[0].Value!));
        HashSet<Type> seen = [];
        SortedSet<string> names = new(StringComparer.Ordinal);

        // A type held by a stored type is stored with it.
        while (left.TryDequeue(out Type? type))
        {
            if (!seen.Add(type))
            {
                continue;
            }

            JsonTypeInfo info = context.GetTypeInfo(type) ?? throw new InvalidOperationException(type.FullName);
            if (info.ElementType is { } element)
            {
                left.Enqueue(element);
            }

            if (Nullable.GetUnderlyingType(type) is { } underlying)
            {
                left.Enqueue(underlying);
            }

            foreach (JsonPropertyInfo property in info.Properties.Where(static p => p.Get is not null))
            {
                _ = names.Add(type.Name + "." + property.Name);
                left.Enqueue(property.PropertyType);
            }
        }

        Assert.Equal(s_stored, names);
    }
}
