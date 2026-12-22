// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel.Routing;

/// <summary>
/// Distribution behaviour outside working hours.
/// </summary>
public enum OffHoursPolicy : byte
{
    /// <summary>Distribute as usual.</summary>
    AssignAnyway = 1,
    /// <summary>Distribute only to online agents.</summary>
    OnlineOnly = 2,
    /// <summary>Leave unassigned until working hours resume.</summary>
    Queue = 3,
}
