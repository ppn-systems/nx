// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Adapts the channel friend socket calls to <see cref="IChannelFriendRequestClient"/>. Stateless: it holds only the
/// socket and keeps, logs and formats nothing, least of all the phone number.
/// </summary>
internal sealed class ChannelFriendRequestSessionService : IChannelFriendRequestClient
{
    private readonly IChannelFriendSocketClient _socket;

    public ChannelFriendRequestSessionService(IChannelFriendSocketClient socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        _socket = socket;
    }

    /// <inheritdoc />
    public async Task<ChannelFriendRequestStart> FindByPhoneAsync(Guid channelAccountId, string phone, CancellationToken ct = default)
        => MapStart(await _socket.FindChannelFriendByPhoneAsync(channelAccountId, phone, ct).ConfigureAwait(false));

    /// <inheritdoc />
    public async Task<ChannelFriendRequestStart> SendAsync(Guid channelAccountId, Guid lookupRequestId, string greeting, CancellationToken ct = default)
        => MapStart(await _socket.SendChannelFriendRequestAsync(channelAccountId, lookupRequestId, greeting, ct).ConfigureAwait(false));

    /// <inheritdoc />
    public async Task<ChannelFriendRequestStart> UndoAsync(Guid channelAccountId, Guid sendRequestId, CancellationToken ct = default)
        => MapStart(await _socket.UndoChannelFriendRequestAsync(channelAccountId, sendRequestId, ct).ConfigureAwait(false));

    /// <inheritdoc />
    public async Task<ChannelFriendRequestPoll> GetAsync(Guid requestId, CancellationToken ct = default)
    {
        ChannelFriendRequestPollOutcome outcome = await _socket.GetChannelFriendRequestAsync(requestId, ct).ConfigureAwait(false);
        return new ChannelFriendRequestPoll(outcome.Status, outcome.RequestStatus, outcome.DisplayName, outcome.ErrorCode);
    }

    private static ChannelFriendRequestStart MapStart(ChannelFriendRequestStartOutcome outcome)
        => new(outcome.Status, outcome.Refusal, outcome.RequestId);
}
