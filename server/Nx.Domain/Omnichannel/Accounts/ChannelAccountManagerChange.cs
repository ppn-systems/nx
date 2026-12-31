// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Accounts;

/// <summary>Outcome of appointing or clearing the manager of a channel account.</summary>
public enum ChannelAccountManagerChange
{
    /// <summary>The channel account (or the requested manager) does not exist in the organization.</summary>
    NotFound = 0,

    /// <summary>The account already had the requested manager; nothing was written.</summary>
    Unchanged = 1,

    /// <summary>The manager was set, replaced or cleared and the change was audited.</summary>
    Applied = 2,
}
