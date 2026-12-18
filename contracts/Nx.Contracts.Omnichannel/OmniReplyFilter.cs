// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Reply-state criterion of a conversation query.
/// </summary>
public enum OmniReplyFilter : byte
{
    /// <summary>No reply filter.</summary>
    Any = 0,
    /// <summary>Customer message not yet answered.</summary>
    Unreplied = 1,
    /// <summary>Read by an agent but not answered.</summary>
    ReadNotReplied = 2,
}
