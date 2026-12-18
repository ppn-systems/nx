// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Lifecycle state of a connector command.</summary>
public enum ConnectorCommandState : short
{
    /// <summary>Waiting to be claimed.</summary>
    Pending = 1,

    /// <summary>Claimed by a connector.</summary>
    Running = 2,

    /// <summary>Completed successfully.</summary>
    Succeeded = 3,

    /// <summary>Completed with an error.</summary>
    Failed = 4,

    /// <summary>Expired before completion.</summary>
    Expired = 5,

    /// <summary>Cancelled by the requester.</summary>
    Cancelled = 6,
}
