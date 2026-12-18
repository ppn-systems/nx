// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Connection lifecycle state of a channel account.</summary>
public enum ChannelAccountState : short
{
    /// <summary>Connector is establishing a session.</summary>
    Connecting = 1,

    /// <summary>Connected and receiving.</summary>
    Active = 2,

    /// <summary>Connected with errors.</summary>
    Degraded = 3,

    /// <summary>Session expired; interactive login required.</summary>
    NeedsRelogin = 4,

    /// <summary>Disabled by an administrator.</summary>
    Disabled = 5,
}
