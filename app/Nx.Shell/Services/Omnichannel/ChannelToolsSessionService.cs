// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Session;
using Nx.Shell.Services.Storage;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Operations;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Shell bridge between <see cref="IChannelOperationSocketClient"/> and <see cref="IChannelToolsWorkspaceSession"/>.</summary>
internal sealed class ChannelToolsSessionService : IChannelToolsWorkspaceSession, IDisposable
{
    private readonly IChannelOperationSocketClient _client;
    private readonly WorkspaceObjectTransferService? _objectTransfer;
    private readonly IDisposable _finishedSub;
    private readonly IDisposable _signalSub;

    public ChannelToolsSessionService(
        IChannelOperationSocketClient client,
        WorkspaceObjectTransferService? objectTransfer = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _objectTransfer = objectTransfer;
        _finishedSub = client.SubscribeOperationFinished(this.OnOperationFinished);
        _signalSub = client.SubscribeLiveSignal(this.OnLiveSignal);
    }

    /// <inheritdoc />
    public event Action<ChannelToolResult>? OperationFinished;

    /// <inheritdoc />
    public event Action<ChannelToolLiveSignal>? LiveSignalReceived;

    /// <inheritdoc />
    public async Task<ChannelToolResult> RunOperationAsync(ChannelToolExecutionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ChannelOperationSnapshotOutcome outcome = await _client.RunWorkspaceOperationAsync(
            new ChannelWorkspaceOperationRequest(
                request.ConversationId,
                request.ChannelAccountId,
                request.MessageId,
                request.Kind,
                request.TargetId,
                request.SecondaryValue,
                request.TextValue,
                request.NumberValue,
                request.SecondNumberValue,
                request.FlagValue,
                request.AttachmentObjectId,
                request.Items),
            ct).ConfigureAwait(false);
        return MapOutcome(outcome);
    }

    /// <inheritdoc />
    public async Task<ChannelToolResult> GetOperationResultAsync(Guid commandId, CancellationToken ct = default)
    {
        ChannelOperationSnapshotOutcome outcome = await _client.GetOperationResultAsync(commandId, ct).ConfigureAwait(false);
        return MapOutcome(outcome);
    }

    /// <inheritdoc />
    public Task<OpStatus> SendTypingAsync(Guid conversationId, bool isTyping, CancellationToken ct = default)
        => _client.SendConversationTypingAsync(conversationId, isTyping, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid ObjectId)> UploadMediaAsync(PickedMediaFile file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        return _objectTransfer is null
            ? Task.FromResult((OpStatus.Unavailable, Guid.Empty))
            : SocketCallGuard.OutcomeAsync(
                () => _objectTransfer.UploadAndCommitAsync(StorageObjectPurpose.ChatAttachment, Guid.Empty, file, ct),
                (OpStatus.Unavailable, Guid.Empty));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _finishedSub.Dispose();
        _signalSub.Dispose();
    }

    private void OnOperationFinished(ChannelOperationFinishedSnapshot snapshot)
        => this.OperationFinished?.Invoke(new ChannelToolResult(
            OpStatus.Ok,
            snapshot.CommandId,
            snapshot.State,
            snapshot.SummaryCode,
            snapshot.TextResult,
            snapshot.NumberResult,
            snapshot.AccountId != Guid.Empty ? snapshot.AccountId : snapshot.ChannelAccountId,
            snapshot.FailureReason,
            MapItems(snapshot.Items)));

    private void OnLiveSignal(ChannelLiveSignalSnapshot snapshot)
        => this.LiveSignalReceived?.Invoke(new ChannelToolLiveSignal(
            snapshot.Kind,
            snapshot.ChannelAccountId,
            snapshot.ConversationId,
            snapshot.SummaryCode,
            snapshot.OccurredAtUnixMs));

    private static ChannelToolResult MapOutcome(ChannelOperationSnapshotOutcome outcome)
        => new(
            outcome.Status,
            outcome.CommandId,
            outcome.State,
            outcome.SummaryCode,
            outcome.TextResult,
            outcome.NumberResult,
            outcome.AccountId,
            outcome.FailureReason,
            MapItems(outcome.Items));

    private static IReadOnlyList<ChannelToolItem> MapItems(IReadOnlyList<ChannelOperationItemSnapshot> items)
    {
        if (items.Count == 0)
        {
            return [];
        }

        ChannelToolItem[] mapped = new ChannelToolItem[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            ChannelOperationItemSnapshot item = items[i];
            mapped[i] = new ChannelToolItem(
                item.Id,
                item.SecondaryId,
                item.Title,
                item.Subtitle,
                item.Detail,
                item.Badge,
                item.Count,
                item.TimestampUnixMs,
                item.Enabled);
        }

        return mapped;
    }
}
