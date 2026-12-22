// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.QuickReplies;

/// <summary>
/// Visibility scope of a quick reply.
/// </summary>
public enum QuickReplyScope : byte
{
    /// <summary>Shared with the whole organization.</summary>
    Organization = 1,
    /// <summary>Visible only to its owner.</summary>
    Personal = 2,
}
