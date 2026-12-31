// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Omnichannel;

/// <summary>
/// Composer destination mode inside an omnichannel conversation.
/// </summary>
public enum ComposerMode
{
    /// <summary>Public reply sent to the customer over Zalo/Messenger.</summary>
    PublicReply = 0,

    /// <summary>Internal agent note visible only to teammates inside Nx.</summary>
    InternalNote = 1,
}
