// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>
/// Kind of conversation displayed in the Nx workspace.
/// </summary>
public enum ConversationKind
{
    /// <summary>1-1 internal direct message room.</summary>
    Direct = 1,

    /// <summary>Organization-wide discoverable public channel.</summary>
    PublicChannel = 2,

    /// <summary>Invite-only private channel.</summary>
    PrivateChannel = 3,

    /// <summary>Omnichannel external customer conversation.</summary>
    ExternalCustomer = 4,
}
