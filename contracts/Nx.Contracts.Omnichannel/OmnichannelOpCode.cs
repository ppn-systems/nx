// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Wire opcodes for the Nx omnichannel module (<c>0x4000–0x4FFF</c>).
/// Values are frozen once shipped; append only and never reuse retired opcodes.
/// </summary>
public static class OmnichannelOpCode
{
    /// <summary>Client request starting a Zalo personal QR login.</summary>
    public const ushort StartZaloQrLogin = 0x4000;

    /// <summary>Reply to <c>StartZaloQrLogin</c>.</summary>
    public const ushort StartZaloQrLoginReply = 0x4001;

    /// <summary>Client request cancelling a Zalo QR login. Replies with <c>MutationResult</c>.</summary>
    public const ushort CancelZaloQrLogin = 0x4002;

    /// <summary>Client request listing channel accounts and their health.</summary>
    public const ushort ListChannelAccounts = 0x4004;

    /// <summary>Reply to <c>ListChannelAccounts</c>.</summary>
    public const ushort ListChannelAccountsReply = 0x4005;

    /// <summary>Client request disconnecting a channel account. Replies with <c>MutationResult</c>.</summary>
    public const ushort DisconnectChannelAccount = 0x4006;

    /// <summary>Client request reconnecting a channel account. Replies with <c>MutationResult</c>.</summary>
    public const ushort ReconnectChannelAccount = 0x4008;

    /// <summary>Client request listing conversations visible to the caller.</summary>
    public const ushort SyncOmniConversations = 0x4010;

    /// <summary>Reply to <c>SyncOmniConversations</c>.</summary>
    public const ushort SyncOmniConversationsReply = 0x4011;

    /// <summary>Client request syncing one conversation's messages after a sequence.</summary>
    public const ushort SyncOmniConversation = 0x4012;

    /// <summary>Reply to <c>SyncOmniConversation</c>.</summary>
    public const ushort SyncOmniConversationReply = 0x4013;

    /// <summary>Client request sending an outbound reply to the customer.</summary>
    public const ushort SendOmniReply = 0x4014;

    /// <summary>Reply to <c>SendOmniReply</c>.</summary>
    public const ushort SendOmniReplyReply = 0x4015;

    /// <summary>Client request adding an internal note (never sent to the customer).</summary>
    public const ushort AddOmniInternalNote = 0x4016;

    /// <summary>Reply to <c>AddOmniInternalNote</c>.</summary>
    public const ushort AddOmniInternalNoteReply = 0x4017;

    /// <summary>Client request replacing conversation assignees. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetOmniConversationAssignees = 0x4018;

    /// <summary>Client request changing conversation state. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetOmniConversationState = 0x401A;

    /// <summary>Client request marking a conversation read. Replies with <c>MutationResult</c>.</summary>
    public const ushort MarkOmniConversationRead = 0x401C;

    /// <summary>Client request reading routing settings of a channel account.</summary>
    public const ushort GetOmniRoutingSettings = 0x4020;

    /// <summary>Reply to <c>GetOmniRoutingSettings</c>.</summary>
    public const ushort GetOmniRoutingSettingsReply = 0x4021;

    /// <summary>Client request replacing routing settings. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetOmniRoutingSettings = 0x4022;

    /// <summary>Client request listing agent receive status and load.</summary>
    public const ushort ListOmniAgentAvailability = 0x4024;

    /// <summary>Reply to <c>ListOmniAgentAvailability</c>.</summary>
    public const ushort ListOmniAgentAvailabilityReply = 0x4025;

    /// <summary>Client request setting an agent receive status. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetOmniAgentAvailability = 0x4026;

    /// <summary>Client request claiming an unassigned conversation. Replies with <c>MutationResult</c>.</summary>
    public const ushort TakeOmniConversation = 0x4028;

    /// <summary>Client request restarting the distribution cycle. Replies with <c>MutationResult</c>.</summary>
    public const ushort ResetOmniRoutingCycle = 0x402A;

    /// <summary>Client request listing conversation tags.</summary>
    public const ushort ListOmniTags = 0x4030;

    /// <summary>Reply to <c>ListOmniTags</c>.</summary>
    public const ushort ListOmniTagsReply = 0x4031;

    /// <summary>Client request creating or updating a tag.</summary>
    public const ushort UpsertOmniTag = 0x4032;

    /// <summary>Reply to <c>UpsertOmniTag</c>.</summary>
    public const ushort UpsertOmniTagReply = 0x4033;

    /// <summary>Client request archiving or restoring a tag. Replies with <c>MutationResult</c>.</summary>
    public const ushort ArchiveOmniTag = 0x4034;

    /// <summary>Client request replacing conversation tags. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetOmniConversationTags = 0x4036;

    /// <summary>Client request tagging many conversations.</summary>
    public const ushort BulkTagOmniConversations = 0x4038;

    /// <summary>Reply to <c>BulkTagOmniConversations</c>.</summary>
    public const ushort BulkTagOmniConversationsReply = 0x4039;

    /// <summary>Client request reordering tags. Replies with <c>MutationResult</c>.</summary>
    public const ushort ReorderOmniTags = 0x403A;

    /// <summary>Client request listing quick replies and topics.</summary>
    public const ushort ListOmniQuickReplies = 0x4040;

    /// <summary>Reply to <c>ListOmniQuickReplies</c>.</summary>
    public const ushort ListOmniQuickRepliesReply = 0x4041;

    /// <summary>Client request creating or updating a quick reply.</summary>
    public const ushort UpsertOmniQuickReply = 0x4042;

    /// <summary>Reply to <c>UpsertOmniQuickReply</c>.</summary>
    public const ushort UpsertOmniQuickReplyReply = 0x4043;

    /// <summary>Client request deleting a quick reply. Replies with <c>MutationResult</c>.</summary>
    public const ushort DeleteOmniQuickReply = 0x4044;

    /// <summary>Client request creating or updating a quick-reply topic.</summary>
    public const ushort UpsertOmniQuickReplyTopic = 0x4046;

    /// <summary>Reply to <c>UpsertOmniQuickReplyTopic</c>.</summary>
    public const ushort UpsertOmniQuickReplyTopicReply = 0x4047;

    /// <summary>Client request deleting a quick-reply topic. Replies with <c>MutationResult</c>.</summary>
    public const ushort DeleteOmniQuickReplyTopic = 0x4048;

    /// <summary>Client request querying conversations with filters.</summary>
    public const ushort QueryOmniConversations = 0x4050;

    /// <summary>Reply to <c>QueryOmniConversations</c>.</summary>
    public const ushort QueryOmniConversationsReply = 0x4051;

    /// <summary>Client request reading a contact profile.</summary>
    public const ushort GetOmniContact = 0x4052;

    /// <summary>Reply to <c>GetOmniContact</c>.</summary>
    public const ushort GetOmniContactReply = 0x4053;

    /// <summary>Client request editing a contact name and phone. Replies with <c>MutationResult</c>.</summary>
    public const ushort UpdateOmniContact = 0x4054;

    /// <summary>Client request marking many conversations read.</summary>
    public const ushort BulkMarkOmniConversationsRead = 0x4056;

    /// <summary>Reply to <c>BulkMarkOmniConversationsRead</c>.</summary>
    public const ushort BulkMarkOmniConversationsReadReply = 0x4057;

    /// <summary>Client request sending a reply that quotes an earlier message.</summary>
    public const ushort SendOmniQuotedReply = 0x4060;

    /// <summary>Reply to <c>SendOmniQuotedReply</c>.</summary>
    public const ushort SendOmniQuotedReplyReply = 0x4061;

    /// <summary>Client request recalling an outbound message. Replies with <c>MutationResult</c>.</summary>
    public const ushort RecallOmniMessage = 0x4062;

    /// <summary>Client request reacting to a message. Replies with <c>MutationResult</c>.</summary>
    public const ushort ReactOmniMessage = 0x4064;

    /// <summary>Client request signalling typing. Replies with <c>MutationResult</c>.</summary>
    public const ushort SendOmniTyping = 0x4066;

    /// <summary>Unsolicited server push reporting Zalo QR login progress.</summary>
    public const ushort ZaloQrLoginUpdatedEvent = 0x4800;

    /// <summary>Unsolicited server push reporting a channel account status change.</summary>
    public const ushort ChannelAccountStatusChangedEvent = 0x4801;

    /// <summary>Unsolicited server push delivering a new or updated omnichannel message.</summary>
    public const ushort OmniMessageEvent = 0x4802;

    /// <summary>Unsolicited server push delivering a changed conversation summary.</summary>
    public const ushort OmniConversationChangedEvent = 0x4803;

    /// <summary>Unsolicited server push reporting an agent availability change.</summary>
    public const ushort OmniAgentAvailabilityChangedEvent = 0x4804;

    /// <summary>Unsolicited server push reporting changed tags.</summary>
    public const ushort OmniTagsChangedEvent = 0x4805;

    /// <summary>Unsolicited server push hinting that quick replies changed.</summary>
    public const ushort OmniQuickRepliesChangedEvent = 0x4806;

    /// <summary>Unsolicited server push reporting a changed contact.</summary>
    public const ushort OmniContactChangedEvent = 0x4807;

    /// <summary>Unsolicited server push reporting changed routing settings.</summary>
    public const ushort OmniRoutingSettingsChangedEvent = 0x4808;
}
