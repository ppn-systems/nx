// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Omnichannel.Capabilities.Platforms;

/// <summary>The capability row of Zalo personal accounts and the limits it carries.</summary>
internal static class ZaloPersonalCapabilities
{
    /// <summary>Largest attachment sent to Zalo: 25 MiB. Zalo's own file limit is unknown, so this stays conservative.</summary>
    private const long MaxAttachmentBytes = 25L * 1024 * 1024;

    internal static readonly ChannelCapabilities Row = new()
    {
        Kind = ChannelKind.ZaloPersonal,
        Recall = new RecallCapability(TimeSpan.FromHours(24)),
        Attachments =
        [
            new ChannelAttachmentRule("image/jpeg", MaxAttachmentBytes, true),
            new ChannelAttachmentRule("image/png", MaxAttachmentBytes, true),
            new ChannelAttachmentRule("image/gif", MaxAttachmentBytes, true),
            new ChannelAttachmentRule("image/webp", MaxAttachmentBytes, true),
            new ChannelAttachmentRule("application/pdf", MaxAttachmentBytes, false),
            new ChannelAttachmentRule("audio/aac", MaxAttachmentBytes, false),
            new ChannelAttachmentRule("audio/mp4", MaxAttachmentBytes, false),
            new ChannelAttachmentRule("audio/mpeg", MaxAttachmentBytes, false),
            new ChannelAttachmentRule("audio/ogg", MaxAttachmentBytes, false),
            new ChannelAttachmentRule("audio/wav", MaxAttachmentBytes, false),
        ],
        Linking = AccountLinking.QrLogin,
        Groups = true,
        FriendRequests = true,
        ThreadMarkers = true,
        Mentions = true,
        HistoryPaging = ChannelHistoryPaging.Group,
        UnofficialInterface = true,
        EgressProxy = true,
        Quotes = true,
        QuoteNeedsCliMessageId = true,
        HomeCountry = "VN",
        Polls = true,
        ReceivedFriendRequests = true,
        AccountProfileManagement = true,
        ProviderLabels = true,
        ProviderQuickMessages = true,
        OriginalPhoto = true,
        RichVideoAndLinks = true,
        StickersAndGifs = true,
        GroupManagement = true,
        GroupBoard = true,
        PollManagement = true,
        ConversationTools = true,
        MessagePinsAndReceipts = true,
        FriendDirectory = true,
        VoipCalling = true,
        CataloguesAndProducts = true,
        RemindersAndAutoReply = true,
    };
}
