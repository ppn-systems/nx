// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Contracts.Omnichannel.Operations.C2S;
using Nx.Contracts.Omnichannel.Operations.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Operations;

/// <summary>Socket client for account/workspace operations, live signals, and outbound typing.</summary>
internal sealed class ChannelOperationSocketClient : IChannelOperationSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public ChannelOperationSocketClient(ISocketRequestChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        _channel = channel;
    }

    /// <inheritdoc />
    public Task<ChannelOperationSnapshotOutcome> RunAccountOperationAsync(
        ChannelAccountOperationRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestRefusal.AsAnswerAsync(
            () => _channel.RequestPooledAsync<RunChannelAccountOperation, RunChannelAccountOperationReply, ChannelOperationSnapshotOutcome>(
                req =>
                {
                    req.ChannelAccountId = request.ChannelAccountId;
                    req.Kind = request.Kind;
                    req.TargetId = request.TargetId ?? string.Empty;
                    req.SecondaryValue = request.SecondaryValue ?? string.Empty;
                    req.TextValue = request.TextValue ?? string.Empty;
                    req.NumberValue = request.NumberValue;
                    req.FlagValue = request.FlagValue;
                    req.AttachmentObjectId = request.AttachmentObjectId;
                    req.Items = request.Items is { Length: > 0 } ? [.. request.Items] : [];
                },
                static reply => new ChannelOperationSnapshotOutcome(
                    reply.Status,
                    reply.CommandId,
                    reply.State,
                    reply.SummaryCode,
                    reply.TextResult,
                    reply.NumberResult,
                    reply.AccountId,
                    reply.FailureReason,
                    CopyItems(reply.Items)),
                ct),
            static status => RefusedOperation(status));
    }

    /// <inheritdoc />
    public Task<ChannelOperationSnapshotOutcome> RunWorkspaceOperationAsync(
        ChannelWorkspaceOperationRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestRefusal.AsAnswerAsync(
            () => _channel.RequestPooledAsync<RunChannelWorkspaceOperation, RunChannelWorkspaceOperationReply, ChannelOperationSnapshotOutcome>(
                req =>
                {
                    req.ConversationId = request.ConversationId;
                    req.ChannelAccountId = request.ChannelAccountId;
                    req.MessageId = request.MessageId;
                    req.Kind = request.Kind;
                    req.TargetId = request.TargetId ?? string.Empty;
                    req.SecondaryValue = request.SecondaryValue ?? string.Empty;
                    req.TextValue = request.TextValue ?? string.Empty;
                    req.NumberValue = request.NumberValue;
                    req.SecondNumberValue = request.SecondNumberValue;
                    req.FlagValue = request.FlagValue;
                    req.AttachmentObjectId = request.AttachmentObjectId;
                    req.Items = request.Items is { Length: > 0 } ? [.. request.Items] : [];
                },
                static reply => new ChannelOperationSnapshotOutcome(
                    reply.Status,
                    reply.CommandId,
                    reply.State,
                    reply.SummaryCode,
                    reply.TextResult,
                    reply.NumberResult,
                    reply.AccountId,
                    reply.FailureReason,
                    CopyItems(reply.Items)),
                ct),
            static status => RefusedOperation(status));
    }

    /// <inheritdoc />
    public Task<ChannelOperationSnapshotOutcome> GetOperationResultAsync(
        Guid commandId,
        CancellationToken ct = default)
        => RequestRefusal.AsAnswerAsync(
            () => _channel.RequestPooledAsync<GetChannelOperationResult, GetChannelOperationResultReply, ChannelOperationSnapshotOutcome>(
                req => req.CommandId = commandId,
                static reply => new ChannelOperationSnapshotOutcome(
                    reply.Status,
                    reply.CommandId,
                    reply.State,
                    reply.SummaryCode,
                    reply.TextResult,
                    reply.NumberResult,
                    reply.AccountId,
                    reply.FailureReason,
                    CopyItems(reply.Items)),
                ct),
            static status => RefusedOperation(status));

    /// <inheritdoc />
    public Task<OpStatus> SendConversationTypingAsync(
        Guid conversationId,
        bool isTyping,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<SendConversationTyping>(
            req =>
            {
                req.ConversationId = conversationId;
                req.IsTyping = isTyping;
            },
            ct);

    /// <inheritdoc />
    public IDisposable SubscribeOperationFinished(Action<ChannelOperationFinishedSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ChannelOperationFinishedEvent>(pkt => callback(CopyFinished(pkt)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeLiveSignal(Action<ChannelLiveSignalSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<ChannelLiveSignalEvent>(pkt => callback(CopyLiveSignal(pkt)));
    }

    private static ChannelOperationSnapshotOutcome RefusedOperation(OpStatus status)
        => new(status, Guid.Empty, ChannelOperationState.Failed, string.Empty, string.Empty, 0, Guid.Empty, string.Empty, []);

    private static IReadOnlyList<ChannelOperationItemSnapshot> CopyItems(ChannelOperationItemWire[] items)
    {
        if (items.Length == 0)
        {
            return [];
        }

        ChannelOperationItemSnapshot[] result = new ChannelOperationItemSnapshot[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            ChannelOperationItemWire item = items[i];
            result[i] = new ChannelOperationItemSnapshot(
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

        return result;
    }

    private static ChannelOperationFinishedSnapshot CopyFinished(ChannelOperationFinishedEvent pkt)
        => new(
            pkt.CommandId,
            pkt.ChannelAccountId,
            pkt.State,
            pkt.SummaryCode,
            pkt.TextResult,
            pkt.NumberResult,
            pkt.AccountId,
            pkt.FailureReason,
            CopyItems(pkt.Items));

    private static ChannelLiveSignalSnapshot CopyLiveSignal(ChannelLiveSignalEvent pkt)
        => new(
            pkt.Kind,
            pkt.ChannelAccountId,
            pkt.ConversationId,
            pkt.SummaryCode,
            pkt.OccurredAtUnixMs);
}
