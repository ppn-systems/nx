// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Storage;

/// <summary>Where a file of the library is kept.</summary>
public enum LibraryPlace : byte
{
    /// <summary>Every place; only as a filter.</summary>
    Any = 0,

    /// <summary>A message of a channel.</summary>
    Channel = 1,

    /// <summary>A message of a 1-1 conversation.</summary>
    Direct = 2,

    /// <summary>A conversation with a customer, or a quick reply.</summary>
    Customer = 3,

    /// <summary>A profile picture or cover, a room picture or the logo.</summary>
    Profile = 4,

    /// <summary>A file of a staff record.</summary>
    StaffRecord = 5,

    /// <summary>An export of personal data.</summary>
    DataExport = 6,

    /// <summary>Held by nothing.</summary>
    Unused = 7,
}
