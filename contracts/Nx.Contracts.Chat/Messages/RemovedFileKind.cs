// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Messages;

/// <summary>What an administrator removed from a message.</summary>
public enum RemovedFileKind : byte
{
    /// <summary>Nothing was removed.</summary>
    None = 0,

    /// <summary>A picture.</summary>
    Picture = 1,

    /// <summary>Any other file.</summary>
    File = 2,
}
