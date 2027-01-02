// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Operations;

namespace Nx.Socket.Omnichannel.Operations;

/// <summary>One structured item returned by a channel platform operation.</summary>
public sealed record ChannelOperationItemSnapshot(
    string Id,
    string SecondaryId,
    string Title,
    string Subtitle,
    string Detail,
    string Badge,
    long Count,
    long TimestampUnixMs,
    bool Enabled);

/// <summary>Request payload for an account-level platform operation.</summary>
public sealed record ChannelAccountOperationRequest(
    Guid ChannelAccountId,
    ChannelAccountOperationKind Kind,
    string TargetId = "",
    string SecondaryValue = "",
    string TextValue = "",
    long NumberValue = 0,
    bool FlagValue = false,
    Guid AttachmentObjectId = default,
    string[]? Items = null);

/// <summary>Request payload for a workspace-level platform operation.</summary>
public sealed record ChannelWorkspaceOperationRequest(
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

/// <summary>Outcome of queueing or reading an account or workspace platform operation.</summary>
public sealed record ChannelOperationSnapshotOutcome(
    OpStatus Status,
    Guid CommandId,
    ChannelOperationState State,
    string SummaryCode,
    string TextResult,
    long NumberResult,
    Guid AccountId,
    string FailureReason,
    IReadOnlyList<ChannelOperationItemSnapshot> Items);

/// <summary>Server push snapshot when a queued channel operation finishes.</summary>
public sealed record ChannelOperationFinishedSnapshot(
    Guid CommandId,
    Guid ChannelAccountId,
    ChannelOperationState State,
    string SummaryCode,
    string TextResult,
    long NumberResult,
    Guid AccountId,
    string FailureReason,
    IReadOnlyList<ChannelOperationItemSnapshot> Items);

/// <summary>Server push snapshot delivering a live channel signal.</summary>
public sealed record ChannelLiveSignalSnapshot(
    ChannelLiveSignalKind Kind,
    Guid ChannelAccountId,
    Guid ConversationId,
    string SummaryCode,
    long OccurredAtUnixMs);
