// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Satellites.Runtime.Outbound;

/// <summary>Per-job delivery progress shared between the loop, the adapter and the ledger.</summary>
public sealed class OutboundAttempt(OutboundJobRecord job)
{
    /// <summary>The claimed job.</summary>
    public OutboundJobRecord Job { get; } = job ?? throw new ArgumentNullException(nameof(job));

    /// <summary>True once the provider call has been fenced; set only by the ledger.</summary>
    public bool SendStarted { get; internal set; }
}
