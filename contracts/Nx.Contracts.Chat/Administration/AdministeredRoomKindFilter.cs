// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Administration;

/// <summary>Which channel kinds a list for administration holds.</summary>
public enum AdministeredRoomKindFilter : byte
{
    /// <summary>Public and private channels.</summary>
    Any = 0,

    /// <summary>Public channels only.</summary>
    Public = 1,

    /// <summary>Private channels only.</summary>
    Private = 2,
}
