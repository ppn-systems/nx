// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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

    /// <summary>Only customers who wait for a reply; the customer inbox alone, asked of the server.</summary>
    NotAnswered = 2,
}
