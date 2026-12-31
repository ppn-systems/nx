// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Polls.C2S;
using Nx.Contracts.Chat.Board.C2S;
using Nx.Contracts.Chat.Contacts.C2S;
using Nx.Contracts.Chat.Labels.C2S;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.Tags.C2S;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// Client-side input limits derived from the wire bound constants of the contracts, so a legitimate user can never
/// build a packet the server rejects with <c>MALFORMED_PACKET</c> (each rejection increments the connection error count).
/// Text limits use the <b>service</b> limit (wire bound minus <see cref="WireBounds.TextSlack"/>), never the wire bound itself.
/// </summary>
public static class ComposerLimits
{
    /// <summary>Maximum options of a poll.</summary>
    public const int MaxPollOptions = CreatePoll.MaxOptions;

    /// <summary>Maximum polls asked for in one request.</summary>
    public const int MaxPollsPerRead = GetPolls.MaxMessageIds;

    /// <summary>Maximum chat message body in UTF-8 bytes (untrimmed).</summary>
    public const int ChatBodyUtf8Bytes = SendMessage.MaxBodyUtf8Bytes;

    /// <summary>Maximum edited chat message body in UTF-8 bytes (untrimmed).</summary>
    public const int EditBodyUtf8Bytes = EditMessage.MaxBodyUtf8Bytes;

    /// <summary>Maximum omnichannel customer message length in characters.</summary>
    public const int ChannelBodyLength = SendChannelMessage.MaxBody - WireBounds.TextSlack;

    /// <summary>Maximum internal note length in characters.</summary>
    public const int NoteBodyLength = AddInternalNote.MaxBody - WireBounds.TextSlack;

    /// <summary>Maximum structured mentions carried by one message.</summary>
    public const int MaxMentions = SendMessage.MaxMentionIds;

    /// <summary>Maximum outbound mentions of one customer message.</summary>
    public const int MaxChannelMentions = SendChannelMessage.MaxMentions;

    /// <summary>Maximum members added to a room, or invited when creating one, per request.</summary>
    public const int MaxMembersPerRequest = AddRoomMembers.MaxMemberIds;

    /// <summary>Maximum tags the inbox filters by at once.</summary>
    public const int MaxInboxTags = ListInboxConversations.MaxTagIds;

    /// <summary>Maximum assignees of one conversation.</summary>
    public const int MaxAssignees = SetConversationAssignees.MaxAssigneeMemberIds;

    /// <summary>Maximum conversations in one bulk read or bulk tag request.</summary>
    public const int MaxBulkConversations = BulkTagConversations.MaxConversationIds;

    /// <summary>Maximum source contacts merged into one contact.</summary>
    public const int MaxMergeSources = MergeContacts.MaxSourceContactIds;

    /// <summary>Maximum tags on one omnichannel conversation.</summary>
    public const int MaxTagsPerConversation = SetConversationTags.MaxTagIds;

    /// <summary>Maximum conversation labels on one room.</summary>
    public const int MaxLabelsPerRoom = SetRoomConversationLabels.MaxLabelIds;

    /// <summary>Maximum rooms in one conversation label.</summary>
    public const int MaxRoomsPerLabel = UpsertConversationLabel.MaxRoomIds;

    /// <summary>Room name length.</summary>
    public const int RoomName = CreateChannel.MaxName - WireBounds.TextSlack;

    /// <summary>Room topic length.</summary>
    public const int RoomTopic = CreateChannel.MaxTopic - WireBounds.TextSlack;

    /// <summary>Profile display name length.</summary>
    public const int DisplayName = UpdateOwnProfile.MaxDisplayName - WireBounds.TextSlack;

    /// <summary>Profile bio length.</summary>
    public const int BioDescription = UpdateOwnProfile.MaxBioDescription - WireBounds.TextSlack;

    /// <summary>Profile phone number length.</summary>
    public const int PhoneNumber = UpdateOwnProfile.MaxPhoneNumber - WireBounds.TextSlack;

    /// <summary>Conversation label name length.</summary>
    public const int LabelName = UpsertConversationLabel.MaxName - WireBounds.TextSlack;

    /// <summary>Room board item title length.</summary>
    public const int BoardTitle = UpsertRoomBoardItem.MaxTitle - WireBounds.TextSlack;

    /// <summary>Room board item content length.</summary>
    public const int BoardContent = UpsertRoomBoardItem.MaxContent - WireBounds.TextSlack;

    /// <summary>
    /// Notes and reminders one room's board holds. The server's rule; a test ties the two, because the app does not
    /// reference the server's domain.
    /// </summary>
    public const int BoardItemsPerRoom = 200;

    /// <summary>Message search query length.</summary>
    public const int SearchQuery = SearchRoomMessages.MaxQuery - WireBounds.TextSlack;

    /// <summary>Friend request greeting length.</summary>
    public const int Greeting = SendFriendRequest.MaxGreeting - WireBounds.TextSlack;

    /// <summary>Omnichannel contact display name length.</summary>
    public const int ContactDisplayName = UpdateContact.MaxDisplayName - WireBounds.TextSlack;

    /// <summary>Quick reply shortcut length.</summary>
    public const int QuickReplyShortcut = QuickReplyWire.MaxShortcut - WireBounds.TextSlack;

    /// <summary>Quick reply title length.</summary>
    public const int QuickReplyTitle = QuickReplyWire.MaxTitle - WireBounds.TextSlack;

    /// <summary>Quick reply body length (compared untrimmed by the service).</summary>
    public const int QuickReplyBody = QuickReplyWire.MaxBody;

    /// <summary>Sign-in organization slug length.</summary>
    public const int OrganizationSlug = SignInWithPassword.MaxOrganizationSlug;

    /// <summary>Sign-in e-mail length.</summary>
    public const int Email = SignInWithPassword.MaxEmail;

    /// <summary>Password length (sign-in and change password).</summary>
    public const int Password = SignInWithPassword.MaxPassword;

    /// <summary>Returns whether a chat message body fits the byte limit.</summary>
    /// <param name="body">Candidate text.</param>
    /// <returns><see langword="true"/> when within <see cref="ChatBodyUtf8Bytes"/> UTF-8 bytes.</returns>
    public static bool ChatBodyFits(string? body) => WireBounds.WithinUtf8Bytes(body ?? string.Empty, ChatBodyUtf8Bytes);

    /// <summary>Returns whether an edited message body fits the byte limit.</summary>
    /// <param name="body">Candidate text.</param>
    /// <returns><see langword="true"/> when within <see cref="EditBodyUtf8Bytes"/> UTF-8 bytes.</returns>
    public static bool EditBodyFits(string? body) => WireBounds.WithinUtf8Bytes(body ?? string.Empty, EditBodyUtf8Bytes);

    /// <summary>
    /// Returns the longest text, in characters, of a reply or note in a customer conversation: the platform's own cap where
    /// it has one, never for an internal note, which does not leave for the platform.
    /// </summary>
    /// <param name="channel">The platform of the conversation.</param>
    /// <param name="isInternalNote">True when the composer is in internal-note mode.</param>
    /// <returns>The limit.</returns>
    public static int CustomerTextLimit(ChannelKind? channel, bool isInternalNote)
    {
        if (isInternalNote)
        {
            return NoteBodyLength;
        }

        return channel is ChannelKind kind && ChannelCapabilitiesTable.For(kind).MaxTextChars is int max
            ? Math.Min(max, ChannelBodyLength)
            : ChannelBodyLength;
    }

    /// <summary>The smallest limit of a reply on any platform: what a customer whose platform is not known is held to.</summary>
    public static int SmallestCustomerTextLimit
    {
        get
        {
            int smallest = ChannelBodyLength;
            for (int i = 0; i < ChannelCapabilitiesTable.All.Count; i++)
            {
                smallest = Math.Min(smallest, CustomerTextLimit(ChannelCapabilitiesTable.All[i].Kind, isInternalNote: false));
            }

            return smallest;
        }
    }

    /// <summary>
    /// Returns <paramref name="text"/> in the form it leaves in and is counted in: trimmed and composed, which an input
    /// method does not always deliver. The server and the connectors count its UTF-16 code units.
    /// </summary>
    /// <param name="text">Candidate text.</param>
    /// <returns>The text to send.</returns>
    public static string SentForm(string? text)
    {
        try
        {
            return VietnameseTextFolder.NormalizeForSend(text);
        }
        catch (ArgumentException)
        {
            // Half of a surrogate pair, while it is typed: it cannot be composed yet.
            return text?.Trim() ?? string.Empty;
        }
    }

    /// <summary>Returns whether a composer body fits the limit of the destination kind.</summary>
    /// <param name="body">Candidate text.</param>
    /// <param name="isOmnichannelRoom">True for an omnichannel conversation.</param>
    /// <param name="isInternalNote">True when the composer is in internal-note mode.</param>
    /// <param name="channel">The platform of the conversation, or <see langword="null"/> for internal chat.</param>
    /// <returns><see langword="true"/> when the body can be sent.</returns>
    public static bool BodyFits(string? body, bool isOmnichannelRoom, bool isInternalNote, ChannelKind? channel)
    {
        string text = body ?? string.Empty;
        return isOmnichannelRoom || isInternalNote
            ? SentForm(text).Length <= CustomerTextLimit(channel, isInternalNote)
            : ChatBodyFits(text);
    }

    /// <summary>Returns whether a selection of <paramref name="count"/> items is within <paramref name="max"/>.</summary>
    /// <param name="count">Selected item count.</param>
    /// <param name="max">Inclusive maximum.</param>
    /// <returns><see langword="true"/> when the request can be sent as one packet.</returns>
    public static bool SelectionFits(int count, int max) => count <= max;

    /// <summary>
    /// Returns <paramref name="expanded"/> when it still fits the destination limit, otherwise <paramref name="original"/>
    /// (emoji shortcut expansion can grow a body past the byte limit).
    /// </summary>
    /// <param name="expanded">Body after shortcut expansion.</param>
    /// <param name="original">Body before shortcut expansion.</param>
    /// <param name="isOmnichannelRoom">True for an omnichannel conversation.</param>
    /// <param name="isInternalNote">True when the composer is in internal-note mode.</param>
    /// <param name="channel">The platform of the conversation, or <see langword="null"/> for internal chat.</param>
    /// <returns>The body to send.</returns>
    public static string PreferIfFits(string expanded, string original, bool isOmnichannelRoom, bool isInternalNote, ChannelKind? channel)
        => BodyFits(expanded, isOmnichannelRoom, isInternalNote, channel) ? expanded : original;
}
