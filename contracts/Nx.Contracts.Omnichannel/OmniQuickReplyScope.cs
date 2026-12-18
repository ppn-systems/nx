// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Visibility scope of a quick reply.
/// </summary>
public enum OmniQuickReplyScope : byte
{
    /// <summary>Shared with the whole organization.</summary>
    Organization = 1,
    /// <summary>Visible only to its owner.</summary>
    Personal = 2,
}
