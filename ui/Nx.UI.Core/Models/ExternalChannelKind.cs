// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>
/// External omnichannel provider for customer conversations.
/// </summary>
public enum ExternalChannelKind
{
    /// <summary>Internal organization chat (no external channel).</summary>
    None = 0,

    /// <summary>Zalo personal account via <c>Zalo.Net</c>.</summary>
    ZaloPersonal = 1,

    /// <summary>Facebook Page Messenger via Meta Graph API.</summary>
    FacebookMessenger = 2,
}
