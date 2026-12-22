// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;

namespace Nx.Socket.Omnichannel;

/// <summary>
/// Client copy of a channel account. <paramref name="StateReason"/> and <paramref name="LastConnectedAtUnixMs"/> are
/// empty for callers without channel account management. <paramref name="ManagerMemberId"/> is the appointed manager member,
/// or <see cref="Guid.Empty"/>, and is visible to every reader.
/// </summary>
public sealed record ChannelAccountSnapshot(
    Guid ChannelAccountId,
    ChannelKind Kind,
    string DisplayName,
    ChannelAccountState State,
    string StateReason,
    long LastConnectedAtUnixMs,
    Guid ManagerMemberId = default);
