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
}
