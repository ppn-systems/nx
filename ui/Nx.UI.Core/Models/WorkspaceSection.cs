// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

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
}
