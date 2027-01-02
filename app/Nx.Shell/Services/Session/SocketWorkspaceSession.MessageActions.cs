// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Services.Timeline;
using Nx.UI.Core.Omnichannel;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    private readonly MessageActionSessionService _messageActions;

    /// <inheritdoc />
    public Task<ChannelRecallResult> RecallChannelMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _channelRecall.RecallAsync(roomId, messageId, ct);
}
