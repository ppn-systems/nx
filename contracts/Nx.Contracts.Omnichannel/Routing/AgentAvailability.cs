// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel.Routing;

/// <summary>
/// Whether an agent receives automatically distributed conversations.
/// </summary>
public enum AgentAvailability : byte
{
    /// <summary>Receives new conversations.</summary>
    Available = 1,
    /// <summary>Temporarily skipped.</summary>
    Away = 2,
    /// <summary>Never receives automatic assignments.</summary>
    Locked = 3,
}
