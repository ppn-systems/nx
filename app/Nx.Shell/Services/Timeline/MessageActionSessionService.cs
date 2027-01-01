// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.UI.Core.Messages.Abstractions;

namespace Nx.Shell.Services.Timeline;

/// <summary>Edit and recall of existing chat messages over the socket; the row converges through the room timeline push.</summary>
internal sealed class MessageActionSessionService : IChatMessageActionWorkspaceSession
{
    private readonly IChatMessageSocketClient _socket;

    public MessageActionSessionService(IChatMessageSocketClient socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        _socket = socket;
    }

    public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(() => _socket.EditMessageAsync(roomId, messageId, body, ct), static status => status);

    public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(() => _socket.RecallMessageAsync(roomId, messageId, ct), static status => status);
}
