// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Wire opcodes for the Nx omnichannel module (<c>0x4000–0x4FFF</c>).
/// Development phase: values may change with their handlers, clients, tests and manifest in one PR; retired values are not reused in the same cycle.
/// </summary>
public static class OmnichannelOpCode
{
    // Retired, do not reuse in this cycle: 0x4017, 0x401A, 0x4050, 0x4051, 0x4060, 0x4061.

    /// <summary>Client request starting a QR login.</summary>
    public const ushort StartQrLogin = 0x4000;

    /// <summary>Reply to <c>StartQrLogin</c>.</summary>
    public const ushort StartQrLoginReply = 0x4001;

    /// <summary>Client request cancelling a QR login. Replies with <c>MutationResult</c>.</summary>
    public const ushort CancelQrLogin = 0x4002;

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

    /// <summary>Client request connecting an account of a platform linked by access token. Replies with <c>MutationResult</c>.</summary>
    public const ushort ConnectAccessTokenAccount = 0x400C;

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
    public const ushort SendChannelMessageReply = 0x4015;

    /// <summary>Client request adding an internal note (never sent to the customer).</summary>
    public const ushort AddInternalNote = 0x4016;

    /// <summary>Client request replacing conversation assignees. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetConversationAssignees = 0x4018;

    /// <summary>Client request setting pin, mute or manual-unread of a conversation. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetConversationMarker = 0x4019;

    /// <summary>Client request marking a conversation read. Replies with <c>MutationResult</c>.</summary>
    public const ushort MarkConversationRead = 0x401C;

    /// <summary>Client request reading one conversation visible to the caller.</summary>
    public const ushort GetConversation = 0x401E;

    /// <summary>Reply to <c>GetConversation</c>.</summary>
    public const ushort GetConversationReply = 0x401F;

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

    /// <summary>Client request tagging many conversations. Replies with <c>MutationResult</c>.</summary>
    public const ushort BulkTagConversations = 0x4038;

    /// <summary>Client request listing quick replies.</summary>
    public const ushort ListQuickReplies = 0x4040;

    /// <summary>Reply to <c>ListQuickReplies</c>.</summary>
    public const ushort ListQuickRepliesReply = 0x4041;

    /// <summary>Client request creating or updating a quick reply template.</summary>
    public const ushort UpsertQuickReplyTemplate = 0x4042;

    /// <summary>Reply to <c>UpsertQuickReplyTemplate</c>.</summary>
    public const ushort UpsertQuickReplyTemplateReply = 0x4043;

    /// <summary>Client request deleting a quick reply template. Replies with <c>MutationResult</c>.</summary>
    public const ushort DeleteQuickReplyTemplate = 0x4044;

    /// <summary>Client request reading a contact profile.</summary>
    public const ushort GetContact = 0x4052;

    /// <summary>Reply to <c>GetContact</c>.</summary>
    public const ushort GetContactReply = 0x4053;

    /// <summary>Client request editing a contact name and phone. Replies with <c>MutationResult</c>.</summary>
    public const ushort UpdateContact = 0x4054;

    /// <summary>Client request folding other contacts into a surviving contact. Replies with <c>MutationResult</c>.</summary>
    public const ushort MergeContacts = 0x4058;

    /// <summary>Client request reacting to a message. Replies with <c>MutationResult</c>.</summary>
    public const ushort ReactMessage = 0x4064;

    /// <summary>Client request recalling an agent-sent message for both sides. Replies with <c>MutationResult</c>.</summary>
    public const ushort RecallChannelMessage = 0x4065;

    /// <summary>Client request looking up one user of a channel account by phone. Replies with <c>ChannelFriendRequestStartedReply</c>.</summary>
    public const ushort FindChannelFriendByPhone = 0x4070;

    /// <summary>Reply to <c>FindChannelFriendByPhone</c>, <c>SendChannelFriendRequest</c> and <c>UndoChannelFriendRequest</c>.</summary>
    public const ushort ChannelFriendRequestStartedReply = 0x4071;

    /// <summary>Client request sending one friend request to a previously found user. Replies with <c>ChannelFriendRequestStartedReply</c>.</summary>
    public const ushort SendChannelFriendRequest = 0x4072;

    /// <summary>Client request withdrawing one friend request this channel account sent. Replies with <c>ChannelFriendRequestStartedReply</c>.</summary>
    public const ushort UndoChannelFriendRequest = 0x4073;

    /// <summary>Client request reading the status of a friend lookup or request. Replies with <c>GetChannelFriendRequestReply</c>.</summary>
    public const ushort GetChannelFriendRequest = 0x4074;

    /// <summary>Reply to <c>GetChannelFriendRequest</c>.</summary>
    public const ushort GetChannelFriendRequestReply = 0x4075;

    /// <summary>Client request answering a received friend request. Replies with <c>AnswerChannelFriendInviteReply</c>.</summary>
    public const ushort AnswerChannelFriendInvite = 0x4076;

    /// <summary>Reply to <c>AnswerChannelFriendInvite</c>.</summary>
    public const ushort AnswerChannelFriendInviteReply = 0x4077;

    /// <summary>Client request reading the participants of a group conversation. Replies with <c>GetGroupParticipantsReply</c>.</summary>
    public const ushort GetGroupParticipants = 0x4080;

    /// <summary>Reply to <c>GetGroupParticipants</c>.</summary>
    public const ushort GetGroupParticipantsReply = 0x4081;

    /// <summary>Client request reading stored messages older than a sequence, or queueing a provider fetch when none are stored. Replies with <c>LoadOlderConversationHistoryReply</c>.</summary>
    public const ushort LoadOlderConversationHistory = 0x4082;

    /// <summary>Reply to <c>LoadOlderConversationHistory</c>.</summary>
    public const ushort LoadOlderConversationHistoryReply = 0x4083;

    /// <summary>Client request listing egress proxies.</summary>
    public const ushort ListEgressProxies = 0x4090;

    /// <summary>Reply to <c>ListEgressProxies</c>.</summary>
    public const ushort ListEgressProxiesReply = 0x4091;

    /// <summary>Client request creating or changing an egress proxy.</summary>
    public const ushort UpsertEgressProxy = 0x4092;

    /// <summary>Reply to <c>UpsertEgressProxy</c>.</summary>
    public const ushort UpsertEgressProxyReply = 0x4093;

    /// <summary>Client request deleting an egress proxy. Replies with <c>MutationResult</c>.</summary>
    public const ushort DeleteEgressProxy = 0x4094;

    /// <summary>Client request assigning or removing the egress proxy of a channel account. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetChannelAccountProxy = 0x4096;

    /// <summary>Client request checking an egress proxy. Replies with <c>MutationResult</c>.</summary>
    public const ushort CheckEgressProxy = 0x4098;

    /// <summary>Client request listing the steps of deals.</summary>
    public const ushort ListDealStages = 0x40A0;

    /// <summary>Reply to <c>ListDealStages</c>.</summary>
    public const ushort ListDealStagesReply = 0x40A1;

    /// <summary>Client request creating or updating a step.</summary>
    public const ushort UpsertDealStage = 0x40A2;

    /// <summary>Reply to <c>UpsertDealStage</c>.</summary>
    public const ushort UpsertDealStageReply = 0x40A3;

    /// <summary>Client request archiving or restoring a step. Replies with <c>MutationResult</c>.</summary>
    public const ushort ArchiveDealStage = 0x40A4;

    /// <summary>Client request ordering the steps. Replies with <c>MutationResult</c>.</summary>
    public const ushort ReorderDealStages = 0x40A5;

    /// <summary>Client request reading the deals of a contact.</summary>
    public const ushort GetContactDeals = 0x40A6;

    /// <summary>Reply to <c>GetContactDeals</c>.</summary>
    public const ushort GetContactDealsReply = 0x40A7;

    /// <summary>Client request opening a deal. Replies with <c>DealWriteReply</c>.</summary>
    public const ushort OpenDeal = 0x40A8;

    /// <summary>Reply to every write of one deal.</summary>
    public const ushort DealWriteReply = 0x40A9;

    /// <summary>Client request changing the need and amount of a deal. Replies with <c>DealWriteReply</c>.</summary>
    public const ushort UpdateDeal = 0x40AA;

    /// <summary>Client request moving a deal to a step. Replies with <c>DealWriteReply</c>.</summary>
    public const ushort MoveDealStage = 0x40AB;

    /// <summary>Client request closing a deal. Replies with <c>DealWriteReply</c>.</summary>
    public const ushort CloseDeal = 0x40AC;

    /// <summary>Client request reopening a deal. Replies with <c>DealWriteReply</c>.</summary>
    public const ushort ReopenDeal = 0x40AD;

    /// <summary>Client request reading the follow-ups of a contact.</summary>
    public const ushort GetFollowUps = 0x40B0;

    /// <summary>Reply to <c>GetFollowUps</c>.</summary>
    public const ushort GetFollowUpsReply = 0x40B1;

    /// <summary>Client request setting the follow-up of a customer.</summary>
    public const ushort SetFollowUp = 0x40B2;

    /// <summary>Reply to <c>SetFollowUp</c>.</summary>
    public const ushort SetFollowUpReply = 0x40B3;

    /// <summary>Client request finishing a follow-up, optionally with the next one.</summary>
    public const ushort FinishFollowUp = 0x40B4;

    /// <summary>Reply to <c>FinishFollowUp</c>.</summary>
    public const ushort FinishFollowUpReply = 0x40B5;

    /// <summary>Client request cancelling a follow-up. Replies with <c>MutationResult</c>.</summary>
    public const ushort CancelFollowUp = 0x40B6;

    /// <summary>Sets the follow-up of a customer named alone; answered with <see cref="SetFollowUpReply"/>.</summary>
    public const ushort SetContactFollowUp = 0x40B8;

    /// <summary>Client request reading the customer-care figures of a period.</summary>
    public const ushort GetCareReport = 0x40C0;

    /// <summary>Reply to <c>GetCareReport</c>.</summary>
    public const ushort GetCareReportReply = 0x40C1;

    /// <summary>Client request reading a page of the customers in care.</summary>
    public const ushort ListCustomers = 0x40D0;

    /// <summary>Reply to <c>ListCustomers</c>.</summary>
    public const ushort ListCustomersReply = 0x40D1;

    /// <summary>Client request reading the totals of the customers in care.</summary>
    public const ushort GetCustomerTotals = 0x40D2;

    /// <summary>Reply to <c>GetCustomerTotals</c>.</summary>
    public const ushort GetCustomerTotalsReply = 0x40D3;

    /// <summary>Client request reading a page of the deals closed lately.</summary>
    public const ushort ListClosedDeals = 0x40D4;

    /// <summary>Reply to <c>ListClosedDeals</c>.</summary>
    public const ushort ListClosedDealsReply = 0x40D5;

    /// <summary>Client request reading a filtered page of conversations.</summary>
    public const ushort ListInboxConversations = 0x40E0;

    /// <summary>Reply to <c>ListInboxConversations</c>.</summary>
    public const ushort ListInboxConversationsReply = 0x40E1;

    /// <summary>Client request reading the counts of the inbox filters.</summary>
    public const ushort GetInboxCounts = 0x40E2;

    /// <summary>Reply to <c>GetInboxCounts</c>.</summary>
    public const ushort GetInboxCountsReply = 0x40E3;

    /// <summary>Client request reading the other contacts with the phone number of one contact.</summary>
    public const ushort ListPhoneDuplicates = 0x40F0;

    /// <summary>Reply to <c>ListPhoneDuplicates</c>.</summary>
    public const ushort ListPhoneDuplicatesReply = 0x40F1;

    /// <summary>Client request reading a page of the book of all customers.</summary>
    public const ushort ListCustomerBook = 0x40F2;

    /// <summary>Reply to <c>ListCustomerBook</c>.</summary>
    public const ushort ListCustomerBookReply = 0x40F3;

    /// <summary>Client request adding a customer by hand.</summary>
    public const ushort CreateCustomer = 0x40F4;

    /// <summary>Reply to <c>CreateCustomer</c>.</summary>
    public const ushort CreateCustomerReply = 0x40F5;

    /// <summary>Client request reading the details of a customer.</summary>
    public const ushort GetCustomerDetails = 0x40F6;

    /// <summary>Reply to <c>GetCustomerDetails</c>.</summary>
    public const ushort GetCustomerDetailsReply = 0x40F7;

    /// <summary>Client request replacing the details of a customer.</summary>
    public const ushort SetCustomerDetails = 0x40F8;

    /// <summary>Reply to <c>SetCustomerDetails</c>.</summary>
    public const ushort SetCustomerDetailsReply = 0x40F9;

    /// <summary>Client request adding the customers of a file.</summary>
    public const ushort ImportCustomers = 0x40FA;

    /// <summary>Reply to <c>ImportCustomers</c>.</summary>
    public const ushort ImportCustomersReply = 0x40FB;

    /// <summary>Client request reading a page of an export of customers.</summary>
    public const ushort ExportCustomers = 0x40FC;

    /// <summary>Reply to <c>ExportCustomers</c>.</summary>
    public const ushort ExportCustomersReply = 0x40FD;

    /// <summary>Client request listing pipelines of deals.</summary>
    public const ushort ListDealPipelines = 0x4100;

    /// <summary>Reply to <c>ListDealPipelines</c>.</summary>
    public const ushort ListDealPipelinesReply = 0x4101;

    /// <summary>Client request creating or changing a pipeline.</summary>
    public const ushort UpsertDealPipeline = 0x4102;

    /// <summary>Reply to <c>UpsertDealPipeline</c>.</summary>
    public const ushort UpsertDealPipelineReply = 0x4103;

    /// <summary>Client request archiving or restoring a pipeline.</summary>
    public const ushort ArchiveDealPipeline = 0x4104;

    /// <summary>Reply to <c>ArchiveDealPipeline</c>.</summary>
    public const ushort ArchiveDealPipelineReply = 0x4105;

    /// <summary>Client request making a pipeline the default. Replies with <c>MutationResult</c>.</summary>
    public const ushort SetDefaultDealPipeline = 0x4106;

    /// <summary>Client request putting the shared pipelines, or the caller's own, in a new order. Replies with <c>MutationResult</c>.</summary>
    public const ushort ReorderDealPipelines = 0x4107;

    /// <summary>Client request reading the results of a channel poll from the provider.</summary>
    public const ushort RefreshChannelPoll = 0x4110;

    /// <summary>Reply to <c>RefreshChannelPoll</c>.</summary>
    public const ushort RefreshChannelPollReply = 0x4111;

    /// <summary>Sets the choice of the connected account in a poll.</summary>
    public const ushort VoteChannelPoll = 0x4112;

    /// <summary>Reply to <c>VoteChannelPoll</c>.</summary>
    public const ushort VoteChannelPollReply = 0x4113;

    /// <summary>Creates a poll in a channel group.</summary>
    public const ushort CreateChannelPoll = 0x4114;

    /// <summary>Reply to <c>CreateChannelPoll</c>.</summary>
    public const ushort CreateChannelPollReply = 0x4115;

    /// <summary>Ends a poll.</summary>
    public const ushort EndChannelPoll = 0x4116;

    /// <summary>Reply to <c>EndChannelPoll</c>.</summary>
    public const ushort EndChannelPollReply = 0x4117;

    /// <summary>Asks where a poll act stands.</summary>
    public const ushort GetChannelPollAction = 0x4118;

    /// <summary>Reply to <c>GetChannelPollAction</c>.</summary>
    public const ushort GetChannelPollActionReply = 0x4119;

    /// <summary>Dispatches an account-level channel operation.</summary>
    public const ushort RunChannelAccountOperation = 0x4122;

    /// <summary>Reply to <c>RunChannelAccountOperation</c>.</summary>
    public const ushort RunChannelAccountOperationReply = 0x4123;

    /// <summary>Dispatches a workspace-level channel operation.</summary>
    public const ushort RunChannelWorkspaceOperation = 0x4124;

    /// <summary>Reply to <c>RunChannelWorkspaceOperation</c>.</summary>
    public const ushort RunChannelWorkspaceOperationReply = 0x4125;

    /// <summary>Fetches the current status or result of a queued channel operation.</summary>
    public const ushort GetChannelOperationResult = 0x4126;

    /// <summary>Reply to <c>GetChannelOperationResult</c>.</summary>
    public const ushort GetChannelOperationResultReply = 0x4127;

    /// <summary>Sends an outbound typing indicator for an omnichannel conversation.</summary>
    public const ushort SendConversationTyping = 0x4128;

    /// <summary>Unsolicited server push reporting QR login progress.</summary>
    public const ushort QrLoginUpdatedEvent = 0x4800;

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

    /// <summary>Unsolicited server push reporting the pin, mute and manual-unread state of a conversation.</summary>
    public const ushort ConversationMarkerChangedEvent = 0x4809;

    /// <summary>Unsolicited server push, sent only to the requester, reporting that a provider history fetch finished.</summary>
    public const ushort ConversationHistoryFetchFinishedEvent = 0x480A;

    /// <summary>Unsolicited server push, sent only to members who could see a conversation and no longer can.</summary>
    public const ushort ConversationRemovedEvent = 0x480B;

    /// <summary>Unsolicited server push reporting a changed deal.</summary>
    public const ushort DealChangedEvent = 0x4810;

    /// <summary>Unsolicited server push reporting changed steps or pipelines of deals.</summary>
    public const ushort DealStagesChangedEvent = 0x4811;

    /// <summary>Unsolicited server push reporting the changed open follow-up of a contact.</summary>
    public const ushort FollowUpChangedEvent = 0x4818;

    /// <summary>Unsolicited server push telling a member that a follow-up is due.</summary>
    public const ushort FollowUpDueEvent = 0x4819;

    /// <summary>Server push of a changed channel poll, to everyone who sees the conversation.</summary>
    public const ushort ChannelPollChangedEvent = 0x4820;

    /// <summary>Server push to the requester when a provider read of a poll finished.</summary>
    public const ushort ChannelPollReadFinishedEvent = 0x4821;

    /// <summary>Server push to the requester when a poll act ended.</summary>
    public const ushort ChannelPollActionFinishedEvent = 0x4822;

    /// <summary>Server push of a changed received friend request, to everyone who sees the conversation.</summary>
    public const ushort ChannelFriendInviteChangedEvent = 0x4823;

    /// <summary>Server push to the requester when a channel operation finishes.</summary>
    public const ushort ChannelOperationFinishedEvent = 0x4830;

    /// <summary>Server push delivering a live channel signal (typing, receipt, sync, VoIP).</summary>
    public const ushort ChannelLiveSignalEvent = 0x4831;
}
