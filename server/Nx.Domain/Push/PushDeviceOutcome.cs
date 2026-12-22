// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Push;

/// <summary>Outcome class of one provider send to one device.</summary>
public enum PushDeviceOutcome
{
    /// <summary>Provider accepted the notification.</summary>
    Accepted,

    /// <summary>Provider reported the token dead; the device must be invalidated.</summary>
    InvalidToken,

    /// <summary>Transient failure (429, 5xx, expired credentials); retry later.</summary>
    Retry,

    /// <summary>Permanent rejection that does not mean the token is dead.</summary>
    Rejected,
}
