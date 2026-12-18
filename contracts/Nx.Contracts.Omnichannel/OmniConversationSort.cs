// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Sort order of a conversation query.
/// </summary>
public enum OmniConversationSort : byte
{
    /// <summary>Newest message first.</summary>
    LastMessageDesc = 1,
    /// <summary>Longest-waiting unreplied customer first.</summary>
    WaitingLongest = 2,
}
