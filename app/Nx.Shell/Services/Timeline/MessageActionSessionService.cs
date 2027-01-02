// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;

namespace Nx.Shell.Services.Timeline;

/// <summary>Edit, recall, pin and "delete for me" of existing chat messages over the socket.</summary>
internal sealed class MessageActionSessionService : IChatMessageActionWorkspaceSession
{
    private readonly IChatMessageSocketClient _socket;
    private readonly ChannelRoomStore _channelRooms;
    private readonly ILocalWorkspaceStore _store;
    private readonly IChannelToolsWorkspaceSession? _channelTools;

    public MessageActionSessionService(
        IChatMessageSocketClient socket,
        ChannelRoomStore channelRooms,
        ILocalWorkspaceStore store,
        IChannelToolsWorkspaceSession? channelTools = null)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(channelRooms);
        ArgumentNullException.ThrowIfNull(store);
        _socket = socket;
        _channelRooms = channelRooms;
        _store = store;
        _channelTools = channelTools;
    }

    public Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(() => _socket.EditMessageAsync(roomId, messageId, body, ct), static status => status);

    public Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(() => _socket.RecallMessageAsync(roomId, messageId, ct), static status => status);

    public async Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        if (_channelRooms.Contains(roomId))
        {
            // Omnichannel rooms are not Postgres rooms: "delete for me" stays in-memory only for them.
            return OpStatus.Ok;
        }

        OpStatus status = await SocketCallGuard.RefusableAsync(() => _socket.HideMessageForMeAsync(roomId, messageId, ct), static status => status).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await _store.DeleteMessageAsync(roomId, messageId, ct).ConfigureAwait(false);
        }

        return status;
    }

    public async Task<OpStatus> SetMessagePinnedAsync(Guid roomId, Guid messageId, bool isPinned, CancellationToken ct = default)
    {
        if (_channelRooms.Contains(roomId))
        {
            if (_channelTools is null)
            {
                return OpStatus.Unavailable;
            }

            ChannelToolResult result = await _channelTools.RunOperationAsync(
                new ChannelToolExecutionRequest(
                    roomId,
                    Guid.Empty,
                    messageId,
                    isPinned ? ChannelWorkspaceOperationKind.PinGroupMessage : ChannelWorkspaceOperationKind.UnpinMessage,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    0,
                    0,
                    false,
                    Guid.Empty,
                    []),
                ct).ConfigureAwait(false);
            return result.Status;
        }

        return await SocketCallGuard.RefusableAsync(() => _socket.SetMessagePinnedAsync(roomId, messageId, isPinned, ct), static status => status).ConfigureAwait(false);
    }
}
