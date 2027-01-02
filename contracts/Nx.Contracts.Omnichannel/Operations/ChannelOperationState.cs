// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Operations;

/// <summary>Lifecycle state of an asynchronous channel platform operation.</summary>
public enum ChannelOperationState : byte
{
    /// <summary>Queued or currently running on the connector.</summary>
    Pending = 0,

    /// <summary>Completed successfully.</summary>
    Succeeded = 1,

    /// <summary>Failed or refused.</summary>
    Failed = 2,

    /// <summary>Expired before the connector finished it.</summary>
    Expired = 3,
}
