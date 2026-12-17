// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>
/// Quick filter tabs in the conversation list sidebar.
/// </summary>
public enum ConversationFilterKind
{
    /// <summary>All conversations in the active section.</summary>
    All = 0,

    /// <summary>Only conversations with unread messages.</summary>
    Unread = 1,

    /// <summary>Only conversations with <c>@</c> mentions.</summary>
    Mentions = 2,

    /// <summary>Only public or private channels.</summary>
    Channels = 3,

    /// <summary>Only 1-1 direct messages.</summary>
    Direct = 4,

    /// <summary>Only Zalo personal customer threads.</summary>
    Zalo = 5,

    /// <summary>Only Facebook Page Messenger customer threads.</summary>
    Messenger = 6,
}
