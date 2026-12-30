// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Deals;

/// <summary>Outcome of a write of one deal.</summary>
public enum DealWriteStatus : byte
{
    /// <summary>Stored.</summary>
    Ok = 0,

    /// <summary>The deal, contact, conversation, step or pipeline is unknown.</summary>
    NotFound = 1,

    /// <summary>The write was based on an older version.</summary>
    Stale = 2,

    /// <summary>The contact already has an open deal.</summary>
    OpenDealExists = 3,

    /// <summary>The write does not fit the deal or the contact as they stand, for example an edit of a closed deal.</summary>
    Refused = 4,

    /// <summary>The actor may not put a customer into that pipeline.</summary>
    Forbidden = 5,
}
