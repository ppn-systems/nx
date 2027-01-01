// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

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
    public Task<ChannelFriendRequestStart> FindByPhoneAsync(Guid channelAccountId, string phone, CancellationToken ct = default)
        => StartAsync(() => _socket.FindChannelFriendByPhoneAsync(channelAccountId, phone, ct));

    /// <inheritdoc />
    public Task<ChannelFriendRequestStart> SendAsync(Guid channelAccountId, Guid lookupRequestId, string greeting, CancellationToken ct = default)
        => StartAsync(() => _socket.SendChannelFriendRequestAsync(channelAccountId, lookupRequestId, greeting, ct));

    /// <inheritdoc />
    public Task<ChannelFriendRequestStart> UndoAsync(Guid channelAccountId, Guid sendRequestId, CancellationToken ct = default)
        => StartAsync(() => _socket.UndoChannelFriendRequestAsync(channelAccountId, sendRequestId, ct));

    /// <inheritdoc />
    public Task<ChannelFriendRequestPoll> GetAsync(Guid requestId, CancellationToken ct = default)
        => SocketCallGuard.OutcomeAsync(
            async () =>
            {
                ChannelFriendRequestPollOutcome outcome = await _socket.GetChannelFriendRequestAsync(requestId, ct).ConfigureAwait(false);
                return new ChannelFriendRequestPoll(outcome.Status, outcome.RequestStatus, outcome.DisplayName, outcome.ErrorCode);
            },
            new ChannelFriendRequestPoll(OpStatus.Fault, default, string.Empty, string.Empty));

    // A call that throws is answered as a fault, so the dialog leaves its waiting state and says so.
    private static Task<ChannelFriendRequestStart> StartAsync(Func<Task<ChannelFriendRequestStartOutcome>> call)
        => SocketCallGuard.OutcomeAsync(
            async () => MapStart(await call().ConfigureAwait(false)),
            new ChannelFriendRequestStart(OpStatus.Fault, default, Guid.Empty));

    private static ChannelFriendRequestStart MapStart(ChannelFriendRequestStartOutcome outcome)
        => new(outcome.Status, outcome.Refusal, outcome.RequestId);
}
