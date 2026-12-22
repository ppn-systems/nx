// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Chat.Messages;

/// <summary>
/// Wire representation of a timeline message kind.
/// </summary>
public enum MessageKind : byte
{
    /// <summary>Member-authored message.</summary>
    User = 0,

    /// <summary>Server-generated system timeline event.</summary>
    System = 1,
}
