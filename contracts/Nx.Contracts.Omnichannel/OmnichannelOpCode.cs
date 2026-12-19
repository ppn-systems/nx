// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Wire opcodes for the Nx omnichannel module (<c>0x4000–0x4FFF</c>).
/// Development phase: values may change with their handlers, clients, tests and manifest in one PR; retired values are not reused in the same cycle.
/// </summary>
public static class OmnichannelOpCode
{
    // Retired, do not reuse in this cycle: 0x4017, 0x401A, 0x4050, 0x4051, 0x4060, 0x4061.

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

    /// <summary>Client request appointing or clearing the manager of a channel account. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetChannelAccountManager = 0x400A;

    /// <summary>Client request connecting a Facebook Page as a channel account with its Page access token. Replies with <c>MutationResult</c>.</summary>
    public const ushort ConnectFacebookPage = 0x400C;

    /// <summary>Client request listing conversations visible to the caller.</summary>
    public const ushort SyncConversations = 0x4010;

    /// <summary>Reply to <c>SyncConversations</c>.</summary>
    public const ushort SyncConversationsReply = 0x4011;

    /// <summary>Client request syncing one conversation's messages after a sequence.</summary>
    public const ushort SyncConversation = 0x4012;

    /// <summary>Reply to <c>SyncConversation</c>.</summary>
    public const ushort SyncConversationReply = 0x4013;

    /// <summary>Client request sending an outbound message to the customer.</summary>
    public const ushort SendChannelMessage = 0x4014;

    /// <summary>Reply to <c>SendChannelMessage</c> and <c>AddInternalNote</c>.</summary>
    public const ushort PostMessageReply = 0x4015;

    /// <summary>Client request adding an internal note (never sent to the customer).</summary>
    public const ushort AddInternalNote = 0x4016;

    /// <summary>Client request replacing conversation assignees. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetConversationAssignees = 0x4018;

    /// <summary>Client request marking a conversation read. Replies with <c>MutationResult</c>.</summary>
    public const ushort MarkConversationRead = 0x401C;

    /// <summary>Client request reading routing settings of a channel account.</summary>
    public const ushort GetRoutingSettings = 0x4020;

    /// <summary>Reply to <c>GetRoutingSettings</c>.</summary>
    public const ushort GetRoutingSettingsReply = 0x4021;

    /// <summary>Client request replacing routing settings. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetRoutingSettings = 0x4022;

    /// <summary>Client request listing agent receive status and load.</summary>
    public const ushort ListAgentAvailability = 0x4024;

    /// <summary>Reply to <c>ListAgentAvailability</c>.</summary>
    public const ushort ListAgentAvailabilityReply = 0x4025;

    /// <summary>Client request setting an agent receive status. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetAgentAvailability = 0x4026;

    /// <summary>Client request claiming an unassigned conversation. Replies with <c>MutationResult</c>.</summary>
    public const ushort TakeConversation = 0x4028;

    /// <summary>Client request restarting the distribution cycle. Replies with <c>MutationResult</c>.</summary>
    public const ushort ResetRoutingCycle = 0x402A;

    /// <summary>Client request listing conversation tags.</summary>
    public const ushort ListTags = 0x4030;

    /// <summary>Reply to <c>ListTags</c>.</summary>
    public const ushort ListTagsReply = 0x4031;

    /// <summary>Client request creating or updating a tag.</summary>
    public const ushort UpsertTag = 0x4032;

    /// <summary>Reply to <c>UpsertTag</c>.</summary>
    public const ushort UpsertTagReply = 0x4033;

    /// <summary>Client request archiving or restoring a tag. Replies with <c>MutationResult</c>.</summary>
    public const ushort ArchiveTag = 0x4034;

    /// <summary>Client request replacing conversation tags. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetConversationTags = 0x4036;

    /// <summary>Client request tagging many conversations.</summary>
    public const ushort BulkTagConversations = 0x4038;

    /// <summary>Reply to <c>BulkTagConversations</c>.</summary>
    public const ushort BulkTagConversationsReply = 0x4039;

    /// <summary>Client request reordering tags. Replies with <c>MutationResult</c>.</summary>
    public const ushort ReorderTags = 0x403A;

    /// <summary>Client request listing quick replies and topics.</summary>
    public const ushort ListQuickReplies = 0x4040;

    /// <summary>Reply to <c>ListQuickReplies</c>.</summary>
    public const ushort ListQuickRepliesReply = 0x4041;

    /// <summary>Client request creating or updating a quick reply template.</summary>
    public const ushort UpsertQuickReplyTemplate = 0x4042;

    /// <summary>Reply to <c>UpsertQuickReplyTemplate</c>.</summary>
    public const ushort UpsertQuickReplyTemplateReply = 0x4043;

    /// <summary>Client request deleting a quick reply template. Replies with <c>MutationResult</c>.</summary>
    public const ushort DeleteQuickReplyTemplate = 0x4044;

    /// <summary>Client request creating or updating a quick-reply topic.</summary>
    public const ushort UpsertQuickReplyTopic = 0x4046;

    /// <summary>Reply to <c>UpsertQuickReplyTopic</c>.</summary>
    public const ushort UpsertQuickReplyTopicReply = 0x4047;

    /// <summary>Client request deleting a quick-reply topic. Replies with <c>MutationResult</c>.</summary>
    public const ushort DeleteQuickReplyTopic = 0x4048;

    /// <summary>Client request reading a contact profile.</summary>
    public const ushort GetContact = 0x4052;

    /// <summary>Reply to <c>GetContact</c>.</summary>
    public const ushort GetContactReply = 0x4053;

    /// <summary>Client request editing a contact name and phone. Replies with <c>MutationResult</c>.</summary>
    public const ushort UpdateContact = 0x4054;

    /// <summary>Client request marking many conversations read.</summary>
    public const ushort BulkMarkConversationsRead = 0x4056;

    /// <summary>Reply to <c>BulkMarkConversationsRead</c>.</summary>
    public const ushort BulkMarkConversationsReadReply = 0x4057;

    /// <summary>Client request folding other contacts into a surviving contact. Replies with <c>MutationResult</c>.</summary>
    public const ushort MergeContacts = 0x4058;

    /// <summary>Client request recalling an outbound message. Replies with <c>MutationResult</c>.</summary>
    public const ushort RecallMessage = 0x4062;

    /// <summary>Client request reacting to a message. Replies with <c>MutationResult</c>.</summary>
    public const ushort ReactMessage = 0x4064;

    /// <summary>Client request signalling typing. Replies with <c>MutationResult</c>.</summary>
    public const ushort SendTyping = 0x4066;

    /// <summary>Unsolicited server push reporting Zalo QR login progress.</summary>
    public const ushort ZaloQrLoginUpdatedEvent = 0x4800;

    /// <summary>Unsolicited server push reporting a channel account status change.</summary>
    public const ushort ChannelAccountStatusChangedEvent = 0x4801;

    /// <summary>Unsolicited server push delivering a new or updated omnichannel message.</summary>
    public const ushort ChannelMessageEvent = 0x4802;

    /// <summary>Unsolicited server push delivering a changed conversation summary.</summary>
    public const ushort ConversationChangedEvent = 0x4803;

    /// <summary>Unsolicited server push reporting an agent availability change.</summary>
    public const ushort AgentAvailabilityChangedEvent = 0x4804;

    /// <summary>Unsolicited server push reporting changed tags.</summary>
    public const ushort TagsChangedEvent = 0x4805;

    /// <summary>Unsolicited server push hinting that quick replies changed.</summary>
    public const ushort QuickRepliesChangedEvent = 0x4806;

    /// <summary>Unsolicited server push reporting a changed contact.</summary>
    public const ushort ContactChangedEvent = 0x4807;

    /// <summary>Unsolicited server push reporting changed routing settings.</summary>
    public const ushort RoutingSettingsChangedEvent = 0x4808;
}
