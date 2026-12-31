// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Segregated workspace session port for recalling an agent-sent Zalo message for both sides. The row itself converges through the channel message push.
/// </summary>
public interface IChannelMessageRecallWorkspaceSession
{
    /// <summary>Recalls the caller's own Zalo message; <see cref="ChannelRecallResult.Confirmed"/> reports whether the recalled push followed.</summary>
    Task<ChannelRecallResult> RecallChannelMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default);
}
