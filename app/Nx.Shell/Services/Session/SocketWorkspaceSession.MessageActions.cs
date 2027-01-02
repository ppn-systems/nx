// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Timeline;
using Nx.UI.Core.Omnichannel;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    private readonly MessageActionSessionService _messageActions;

    /// <inheritdoc />
    public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
        => _messageActions.EditMessageAsync(roomId, messageId, body, ct);

    /// <inheritdoc />
    public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _messageActions.RecallMessageAsync(roomId, messageId, ct);

    /// <inheritdoc />
    public Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _messageActions.HideMessageForMeAsync(roomId, messageId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetMessagePinnedAsync(Guid roomId, Guid messageId, bool isPinned, CancellationToken ct = default)
        => _messageActions.SetMessagePinnedAsync(roomId, messageId, isPinned, ct);

    /// <inheritdoc />
    public Task<ChannelRecallResult> RecallChannelMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _channelRecall.RecallAsync(roomId, messageId, ct);
}
