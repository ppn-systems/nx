// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Chat;

/// <summary>
/// Application-level outcome status for chat room and message operations.
/// </summary>
public enum ChatOperationStatus
{
    /// <summary>Operation succeeded.</summary>
    Ok = 0,

    /// <summary>Request parameters violated structural or domain bounds.</summary>
    Invalid = 1,

    /// <summary>Caller lacks an authenticated session.</summary>
    Unauthorized = 2,

    /// <summary>Caller does not have permission to perform the operation.</summary>
    Forbidden = 3,

    /// <summary>Target room, member, or reply message does not exist or is invisible to the caller.</summary>
    NotFound = 4,

    /// <summary>Operation conflicted with current room state.</summary>
    Conflict = 5,

    /// <summary>Rate limit exceeded.</summary>
    RateLimited = 6,
}
