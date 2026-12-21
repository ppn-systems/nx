// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// The single explicit table that names each channel platform and what it can do. Adding a platform is one new row. A pure
/// data table: no I/O, no parsing, no logging.
/// </summary>
public static class ChannelCapabilitiesTable
{
    private static readonly ChannelCapabilities s_zalo = new(
        ChannelKind.ZaloPersonal,
        new RecallCapability(TimeSpan.FromHours(24)),
        null,
        [
            new ChannelAttachmentRule("image/jpeg", ChannelAttachmentCapabilities.ZaloMaxBytes, true),
            new ChannelAttachmentRule("image/png", ChannelAttachmentCapabilities.ZaloMaxBytes, true),
            new ChannelAttachmentRule("image/gif", ChannelAttachmentCapabilities.ZaloMaxBytes, true),
            new ChannelAttachmentRule("image/webp", ChannelAttachmentCapabilities.ZaloMaxBytes, true),
            new ChannelAttachmentRule("application/pdf", ChannelAttachmentCapabilities.ZaloMaxBytes, false),
        ],
        AccountLinking.QrLogin,
        groups: true,
        friendRequests: true,
        threadMarkers: true,
        mentions: true,
        historyPaging: ChannelHistoryPaging.Group);

    private static readonly ChannelCapabilities s_facebook = new(
        ChannelKind.FacebookPage,
        null,
        ChannelAttachmentCapabilities.MessengerMaxTextChars,
        [
            new ChannelAttachmentRule("image/jpeg", ChannelAttachmentCapabilities.MessengerMaxBytes, false),
            new ChannelAttachmentRule("image/png", ChannelAttachmentCapabilities.MessengerMaxBytes, false),
            new ChannelAttachmentRule("image/gif", ChannelAttachmentCapabilities.MessengerMaxBytes, false),
            new ChannelAttachmentRule("application/pdf", ChannelAttachmentCapabilities.MessengerMaxBytes, false),
        ],
        AccountLinking.AccessToken,
        groups: false,
        friendRequests: false,
        threadMarkers: false,
        mentions: false,
        historyPaging: ChannelHistoryPaging.None);

    private static readonly ChannelCapabilities[] s_all = [s_zalo, s_facebook];

    /// <summary>Gets every row, in <see cref="ChannelKind"/> order.</summary>
    public static IReadOnlyList<ChannelCapabilities> All => s_all;

    /// <summary>Gets the capabilities of <paramref name="kind"/>; an undefined kind yields <see cref="ChannelCapabilities.Unsupported(ChannelKind)"/>.</summary>
    /// <param name="kind">The channel kind.</param>
    /// <returns>The row, never <see langword="null"/>.</returns>
    public static ChannelCapabilities For(ChannelKind kind) => kind switch
    {
        ChannelKind.ZaloPersonal => s_zalo,
        ChannelKind.FacebookPage => s_facebook,
        _ => ChannelCapabilities.Unsupported(kind),
    };
}
