// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Workspace;

/// <summary>
/// Primary workspace section on the navigation rail.
/// </summary>
public enum WorkspaceSection
{
    /// <summary>Internal organization chat (DMs, public/private channels).</summary>
    InternalChat = 0,

    /// <summary>Omnichannel customer agent inbox (Zalo personal &amp; Facebook Page Messenger).</summary>
    Omnichannel = 1,

    /// <summary>Intra-organization contacts, friend requests, joined groups, and group invitations.</summary>
    Contacts = 2,

    /// <summary>Mobile personal account and workspace settings hub.</summary>
    PersonalMe = 3,

    /// <summary>The customers in care: the board, the list and the record of a customer.</summary>
    Crm = 4,
}
