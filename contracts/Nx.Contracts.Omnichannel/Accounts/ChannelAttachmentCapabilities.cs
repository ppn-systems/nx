// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Static per-channel table of outbound attachment kinds, size caps and caption support, shared by the server gate, the
/// client composer and the satellites so they agree. A pure lookup: no I/O, no parsing, no logging.
/// </summary>
public static class ChannelAttachmentCapabilities
{
    /// <summary>Largest attachment Zalo accepts: 25 MiB.</summary>
    public const long ZaloMaxBytes = 25L * 1024 * 1024;

    /// <summary>Largest attachment sent to Messenger: 20 MiB, deliberately below Meta's documented 25 MB.</summary>
    public const long MessengerMaxBytes = 20L * 1024 * 1024;

    /// <summary>Longest text the Messenger Send API accepts in one message; shared by the server gate, the client and the sender.</summary>
    public const int MessengerMaxTextChars = 2000;

    private static readonly ChannelAttachmentRule[] s_zalo =
    [
        new("image/jpeg", ZaloMaxBytes, true),
        new("image/png", ZaloMaxBytes, true),
        new("image/gif", ZaloMaxBytes, true),
        new("image/webp", ZaloMaxBytes, true),
        new("application/pdf", ZaloMaxBytes, false),
    ];

    private static readonly ChannelAttachmentRule[] s_messenger =
    [
        new("image/jpeg", MessengerMaxBytes, false),
        new("image/png", MessengerMaxBytes, false),
        new("image/gif", MessengerMaxBytes, false),
        new("application/pdf", MessengerMaxBytes, false),
    ];

    /// <summary>Finds the rule for <paramref name="contentType"/> on <paramref name="kind"/>, or <see langword="null"/> when it is not sendable.</summary>
    public static ChannelAttachmentRule? Find(ChannelKind kind, string? contentType)
    {
        ChannelAttachmentRule[] rules = kind switch
        {
            ChannelKind.ZaloPersonal => s_zalo,
            ChannelKind.FacebookPage => s_messenger,
            _ => [],
        };
        foreach (ChannelAttachmentRule rule in rules)
        {
            if (string.Equals(rule.ContentType, contentType, StringComparison.OrdinalIgnoreCase))
            {
                return rule;
            }
        }

        return null;
    }
}
