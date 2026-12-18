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

    /// <summary>Unsolicited server push reporting Zalo QR login progress.</summary>
    public const ushort ZaloQrLoginUpdatedEvent = 0x4800;

    /// <summary>Unsolicited server push reporting a channel account status change.</summary>
    public const ushort ChannelAccountStatusChangedEvent = 0x4801;

    /// <summary>Unsolicited server push delivering a new or updated omnichannel message.</summary>
    public const ushort OmniMessageEvent = 0x4802;

    /// <summary>Unsolicited server push delivering a changed conversation summary.</summary>
    public const ushort OmniConversationChangedEvent = 0x4803;
}
