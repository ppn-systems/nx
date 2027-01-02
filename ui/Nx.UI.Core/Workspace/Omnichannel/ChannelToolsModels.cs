// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Operations;

namespace Nx.UI.Core.Workspace.Omnichannel;

/// <summary>One structured item returned by a channel workspace operation.</summary>
public sealed record ChannelToolItem(
    string Id,
    string SecondaryId,
    string Title,
    string Subtitle,
    string Detail,
    string Badge,
    long Count,
    long TimestampUnixMs,
    bool Enabled);

/// <summary>Outcome of running or polling a channel workspace operation.</summary>
public sealed record ChannelToolResult(
    OpStatus Status,
    Guid CommandId,
    ChannelOperationState State,
    string SummaryCode,
    string TextResult,
    long NumberResult,
    Guid AccountId,
    string FailureReason,
    IReadOnlyList<ChannelToolItem> Items);

/// <summary>Transient live signal received for an omnichannel conversation or account.</summary>
public sealed record ChannelToolLiveSignal(
    ChannelLiveSignalKind Kind,
    Guid ChannelAccountId,
    Guid ConversationId,
    string SummaryCode,
    long OccurredAtUnixMs);

/// <summary>Parameters for executing a channel workspace operation.</summary>
public sealed record ChannelToolExecutionRequest(
    Guid ConversationId,
    Guid ChannelAccountId,
    Guid MessageId,
    ChannelWorkspaceOperationKind Kind,
    string TargetId = "",
    string SecondaryValue = "",
    string TextValue = "",
    long NumberValue = 0,
    long SecondNumberValue = 0,
    bool FlagValue = false,
    Guid AttachmentObjectId = default,
    string[]? Items = null);
