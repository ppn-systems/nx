// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Operations;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Account/workspace platform operations, live signals, and outbound typing.</summary>
public interface IChannelOperationSocketClient
{
    /// <summary>Queues an account-level platform operation.</summary>
    Task<ChannelOperationSnapshotOutcome> RunAccountOperationAsync(
        ChannelAccountOperationRequest request,
        CancellationToken ct = default);

    /// <summary>Queues a workspace-level platform operation.</summary>
    Task<ChannelOperationSnapshotOutcome> RunWorkspaceOperationAsync(
        ChannelWorkspaceOperationRequest request,
        CancellationToken ct = default);

    /// <summary>Queries the current status or result of a queued channel operation.</summary>
    Task<ChannelOperationSnapshotOutcome> GetOperationResultAsync(
        Guid commandId,
        CancellationToken ct = default);

    /// <summary>Sends an outbound typing indicator for a conversation.</summary>
    Task<OpStatus> SendConversationTypingAsync(
        Guid conversationId,
        bool isTyping,
        CancellationToken ct = default);

    /// <summary>Subscribes to completed channel operation events.</summary>
    IDisposable SubscribeOperationFinished(Action<ChannelOperationFinishedSnapshot> callback);

    /// <summary>Subscribes to live channel signal events (typing, receipts, sync, VoIP).</summary>
    IDisposable SubscribeLiveSignal(Action<ChannelLiveSignalSnapshot> callback);
}
