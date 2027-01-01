// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;

namespace Nx.Socket.Omnichannel.Accounts;

/// <summary>
/// Client copy of a channel account. <paramref name="StateReason"/> and <paramref name="LastConnectedAtUnixMs"/> are
/// empty for callers without channel account management. <paramref name="ManagerMemberId"/> is the appointed manager member,
/// or <see cref="Guid.Empty"/>, and is visible to every reader. <paramref name="EgressProxyId"/> is the assigned proxy, and
/// <see cref="Guid.Empty"/> without one or without channel account management. <paramref name="DownSinceUnixMs"/> and
/// <paramref name="IsUnserved"/> say since when a channel is down and that no connector serves it; they are 0 and
/// <see langword="false"/> without channel account management.
/// </summary>
public sealed record ChannelAccountSnapshot(
    Guid ChannelAccountId,
    ChannelKind Kind,
    string DisplayName,
    ChannelAccountState State,
    string StateReason,
    long LastConnectedAtUnixMs,
    Guid ManagerMemberId = default,
    Guid EgressProxyId = default,
    long DownSinceUnixMs = 0,
    bool IsUnserved = false);
