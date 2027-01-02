// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace.Omnichannel;

namespace Nx.UI.Core.Workspace.Abstractions;

/// <summary>Client port for extended channel workspace operations, live signals, and outbound typing.</summary>
public interface IChannelToolsWorkspaceSession
{
    /// <summary>Raised when a queued channel operation completes.</summary>
    event Action<ChannelToolResult>? OperationFinished;

    /// <summary>Raised when a live channel signal arrives.</summary>
    event Action<ChannelToolLiveSignal>? LiveSignalReceived;

    /// <summary>Queues a workspace-level channel operation.</summary>
    Task<ChannelToolResult> RunOperationAsync(ChannelToolExecutionRequest request, CancellationToken ct = default);

    /// <summary>Queries the current status or result of a queued channel operation.</summary>
    Task<ChannelToolResult> GetOperationResultAsync(Guid commandId, CancellationToken ct = default);

    /// <summary>Sends an outbound typing indicator for an omnichannel conversation.</summary>
    Task<OpStatus> SendTypingAsync(Guid conversationId, bool isTyping, CancellationToken ct = default);

    /// <summary>Uploads a media file to object storage for use in a channel workspace operation.</summary>
    Task<(OpStatus Status, Guid ObjectId)> UploadMediaAsync(PickedMediaFile file, CancellationToken ct = default);
}
