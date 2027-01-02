// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Operations;

namespace Nx.Abstractions.Omnichannel.Operations;

/// <summary>One structured item returned by a channel operation.</summary>
public sealed record ChannelOperationItemResult(
    string Id,
    string SecondaryId,
    string Title,
    string Subtitle,
    string Detail,
    string Badge,
    long Count,
    long TimestampUnixMs,
    bool Enabled);

/// <summary>Result of queueing or reading an account or workspace channel operation.</summary>
public sealed record ChannelOperationOutcome(
    OpStatus Status,
    Guid CommandId,
    ChannelOperationState State,
    string SummaryCode,
    string TextResult,
    long NumberResult,
    Guid AccountId,
    string FailureReason,
    IReadOnlyList<ChannelOperationItemResult> Items);

/// <summary>Input for <see cref="IChannelOperationService.RunAccountOperationAsync"/>.</summary>
public sealed record RunAccountOperationInput(
    Guid ChannelAccountId,
    ChannelAccountOperationKind Kind,
    string TargetId,
    string SecondaryValue,
    string TextValue,
    long NumberValue,
    bool FlagValue,
    Guid AttachmentObjectId,
    string[] Items);

/// <summary>Input for <see cref="IChannelOperationService.RunWorkspaceOperationAsync"/>.</summary>
public sealed record RunWorkspaceOperationInput(
    Guid ConversationId,
    Guid ChannelAccountId,
    Guid MessageId,
    ChannelWorkspaceOperationKind Kind,
    string TargetId,
    string SecondaryValue,
    string TextValue,
    long NumberValue,
    long SecondNumberValue,
    bool FlagValue,
    Guid AttachmentObjectId,
    string[] Items);

/// <summary>Application service for account operations, workspace operations, and outbound typing.</summary>
public interface IChannelOperationService
{
    /// <summary>Queues an account-level platform operation.</summary>
    Task<ChannelOperationOutcome> RunAccountOperationAsync(
        RequestContext context,
        RunAccountOperationInput input,
        CancellationToken ct = default);

    /// <summary>Queues a workspace-level platform operation.</summary>
    Task<ChannelOperationOutcome> RunWorkspaceOperationAsync(
        RequestContext context,
        RunWorkspaceOperationInput input,
        CancellationToken ct = default);

    /// <summary>Gets the current status or result of a queued channel operation.</summary>
    Task<ChannelOperationOutcome> GetOperationResultAsync(
        RequestContext context,
        Guid commandId,
        CancellationToken ct = default);

    /// <summary>Queues an ephemeral outbound typing indicator for a conversation.</summary>
    Task<OpStatus> SendConversationTypingAsync(
        RequestContext context,
        Guid conversationId,
        bool isTyping,
        CancellationToken ct = default);
}
