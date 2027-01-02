// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>Request payload for <c>ConnectorCommandKind.RunAccountOperation</c>.</summary>
public sealed record ChannelAccountCommandRequest(
    int Operation,
    string TargetId = "",
    string SecondaryValue = "",
    string TextValue = "",
    long NumberValue = 0,
    bool FlagValue = false,
    Guid AttachmentObjectId = default,
    string[]? Items = null);

/// <summary>Request payload for <c>ConnectorCommandKind.RunWorkspaceOperation</c> and <c>SendTyping</c>.</summary>
public sealed record ChannelWorkspaceCommandRequest(
    int Operation,
    string ProviderThreadId = "",
    bool IsGroup = false,
    string ProviderMessageId = "",
    string ProviderCliMessageId = "",
    string TargetId = "",
    string SecondaryValue = "",
    string TextValue = "",
    long NumberValue = 0,
    long SecondNumberValue = 0,
    bool FlagValue = false,
    Guid AttachmentObjectId = default,
    string[]? Items = null);

/// <summary>One structured item returned in <see cref="ChannelOperationCommandResult"/>.</summary>
public sealed record ChannelOperationItemPayload(
    string Id,
    string SecondaryId = "",
    string Title = "",
    string Subtitle = "",
    string Detail = "",
    string Badge = "",
    long Count = 0,
    long TimestampUnixMs = 0,
    bool Enabled = false);

/// <summary>Result payload written back by the connector for platform operations.</summary>
public sealed record ChannelOperationCommandResult(
    string Status,
    string? Reason = null,
    string SummaryCode = "",
    string TextResult = "",
    long NumberResult = 0,
    ChannelOperationItemPayload[]? Items = null);
