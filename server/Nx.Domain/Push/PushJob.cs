// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Domain.Chat.Messages;

namespace Nx.Domain.Push;

/// <summary>A claimed outbox entry together with its active target devices.</summary>
public sealed record PushJob
{
    /// <summary>The claimed privacy-preserving outbox entry (ids and reason only).</summary>
    public required NotificationOutboxEntry Entry { get; init; }

    /// <summary>Active devices of the recipient member.</summary>
    public required IReadOnlyList<PushDeviceRecord> Devices { get; init; }
}
